using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using DeepBridge.Core.Models;
using DeepBridge.Core.Services;

namespace DeepBridge.AI
{
    /// <summary>
    /// 22-feature input vector for the clinical predictor ONNX model.
    /// The property order is critical and must not be changed.
    /// </summary>
    public class ClinicalPredictorInput
    {
        public float NascentLeftCommon    { get; set; }
        public float NascentRightCommon   { get; set; }
        public float NascentLeftInternal  { get; set; }
        public float NascentRightInternal { get; set; }

        public float NascentMax           { get; set; }
        public float NascentMean          { get; set; }
        public float NascentAsymmetry     { get; set; }

        public float CalcVolLeftMm3      { get; set; }
        public float CalcVolRightMm3     { get; set; }
        public float CalcVolTotalMm3     { get; set; }
        public float CalcVolAsymmetry    { get; set; }

        public float CalcDensityMeanHu   { get; set; }
        public float CalcDensityMaxHu    { get; set; }

        public float GradeMaxEncoded     { get; set; }
        public float BilateralSevere     { get; set; }

        public float Symptomatic         { get; set; }
        public float Age                 { get; set; }
        public float SexEncoded          { get; set; }
        public float Hypertension        { get; set; }
        public float Diabetes            { get; set; }
        public float Smoking             { get; set; }
        public float RiskScore           { get; set; }
    }

    /// <summary>
    /// Clinical prediction output from the ONNX model.
    /// </summary>
    public class ClinicalPrediction
    {
        /// <summary>Recommended clinical decision.</summary>
        public ClinicalRecommendation RecommendedDecision { get; set; }

        /// <summary>Confidence in the recommended decision (0..1).</summary>
        public float Confidence { get; set; }

        /// <summary>Probability of surveillance.</summary>
        public float ProbabilitySurveillance { get; set; }

        /// <summary>Probability of medical treatment.</summary>
        public float ProbabilityMedical { get; set; }

        /// <summary>Probability of surgery.</summary>
        public float ProbabilitySurgery { get; set; }

        /// <summary>Top 3 influencing factors in plain language.</summary>
        public List<string> TopInfluencingFactors { get; set; } = new();

        /// <summary>Short clinical justification based on NASCET rules and model output.</summary>
        public string ClinicalJustification { get; set; } = string.Empty;

        /// <summary>True when case is considered high risk (Surgery probability &gt; 0.7 OR NASCET &gt;= 70).</summary>
        public bool IsHighRisk { get; set; }

        /// <summary>
        /// True when model recommendation and simple NASCET-derived rule disagree,
        /// indicating a possible need for urgent multidisciplinary review.
        /// </summary>
        public bool RequiresUrgentReview { get; set; }
    }

    /// <summary>
    /// Loads clinical predictor ONNX model and its metadata, and provides prediction helpers.
    /// The ONNX tensor names and feature order are read from a metadata JSON file
    /// named "clinical_predictor_metadata.json" located beside the .onnx file.
    /// </summary>
    public sealed class ClinicalPredictor : IDisposable
    {
        private InferenceSession? _session;
        private readonly string _modelPath;
        private readonly string _metadataPath;

        private string _inputTensorName = string.Empty;
        private string _outputLabelName = string.Empty;
        private string _outputProbaName = string.Empty;
        private List<string> _featureNames = new();

        private bool _disposed;
        private readonly bool _isExplicitPath;

        /// <summary>
        /// Default constructor: loads model from "models/clinical_predictor.onnx" relative to AppDomain base.
        /// </summary>
        public ClinicalPredictor()
        {
            _isExplicitPath = false;
            _modelPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "clinical_predictor.onnx");
            _metadataPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "clinical_predictor_metadata.json");
            TryLoadMetadata();
            TryLoadSession();
        }

        /// <summary>
        /// Initialises the predictor with explicit paths to the model and metadata files.
        /// </summary>
        /// <param name="modelPath">Path to the .onnx model file.</param>
        /// <param name="metadataPath">Path to metadata JSON (may be null or missing).</param>
        public ClinicalPredictor(string modelPath, string metadataPath)
        {
            _isExplicitPath = true;
            _modelPath = modelPath ?? string.Empty;
            _metadataPath = metadataPath ?? Path.Combine(Path.GetDirectoryName(_modelPath) ?? ".", "clinical_predictor_metadata.json");
            TryLoadMetadata();
            TryLoadSession();
        }

        /// <summary>
        /// Returns true if the ONNX model was loaded successfully.
        /// </summary>
        public bool IsModelAvailable() => _session is not null;

        /// <summary>
        /// Runs ONNX inference and returns a ClinicalPrediction, or null on failure.
        /// Never throws — all exceptions are caught and result in null.
        /// </summary>
        /// <param name="input">Feature vector (order must match metadata feature_names).</param>
        public ClinicalPrediction? Predict(ClinicalPredictorInput input)
        {
            try
            {
                if (_session is null || input is null)
                    return null;

                // Build feature vector according to metadata feature_names if available,
                // otherwise attempt to use property order of ClinicalPredictorInput.
                var names = _featureNames != null && _featureNames.Count == 22
                    ? _featureNames
                    : typeof(ClinicalPredictorInput).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                        .Select(p => p.Name).ToList();

                if (names.Count != 22)
                    return null;

                float[] fv = new float[22];
                var t = typeof(ClinicalPredictorInput);

                for (int i = 0; i < 22; i++)
                {
                    var prop = FindPropertyForFeature(t, names[i]);
                    if (prop != null && prop.PropertyType == typeof(float))
                    {
                        fv[i] = (float)(prop.GetValue(input) ?? 0f);
                    }
                    else
                    {
                        fv[i] = 0f;
                    }
                }

                var tensor = new DenseTensor<float>(fv, new[] { 1, fv.Length });
                var namedInputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor(_inputTensorName, tensor)
                };

                // 1) predicted class label
                long predictedClass = 0;
                using (var labelOut = _session.Run(namedInputs, new[] { _outputLabelName }))
                {
                    var first = labelOut.FirstOrDefault();
                    if (first != null)
                    {
                        // Some models return string labels, some return ints.
                        try
                        {
                            predictedClass = first.AsTensor<long>().First();
                        }
                        catch
                        {
                            try
                            {
                                var s = first.AsTensor<string>().First();
                                if (long.TryParse(s, out var l)) predictedClass = l;
                                else
                                {
                                    var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
                                    {
                                        {"surveillance", 0},
                                        {"medical", 1},
                                        {"surgery", 2}
                                    };
                                    if (map.TryGetValue(s, out var val)) predictedClass = val;
                                }
                            }
                            catch
                            {
                                predictedClass = 0;
                            }
                        }
                    }
                }

                // 2) probabilities
                float p0 = 0f, p1 = 0f, p2 = 0f;
                try
                {
                    using (var probaOut = _session.Run(namedInputs, new[] { _outputProbaName }))
                    {
                        var pv = probaOut.FirstOrDefault();
                        if (pv != null)
                        {
                            // Try several shapes / representations
                            try
                            {
                                var flat = pv.AsTensor<float>().ToArray();
                                if (flat.Length >= 3) { p0 = flat[0]; p1 = flat[1]; p2 = flat[2]; }
                            }
                            catch
                            {
                                try
                                {
                                    var seq = pv.AsEnumerable<NamedOnnxValue>().ToList();
                                    if (seq.Count > 0)
                                    {
                                        // each entry may be a map
                                        try
                                        {
                                            var d = seq[0].AsDictionary<long, float>();
                                            d.TryGetValue(0L, out p0);
                                            d.TryGetValue(1L, out p1);
                                            d.TryGetValue(2L, out p2);
                                        }
                                        catch
                                        {
                                            var dicts = pv.AsEnumerable<IDictionary<long, float>>().ToList();
                                            if (dicts.Count > 0)
                                            {
                                                var d = dicts[0];
                                                d.TryGetValue(0L, out p0);
                                                d.TryGetValue(1L, out p1);
                                                d.TryGetValue(2L, out p2);
                                            }
                                        }
                                    }
                                }
                                catch
                                {
                                    // ignore
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // ignore probability parsing errors
                }

                // If no probabilities were extracted, fallback -> assign probability 1.0 to predicted class
                float probSum = p0 + p1 + p2;
                if (probSum <= 1e-6f)
                {
                    p0 = p1 = p2 = 0f;
                    if (predictedClass == 0) p0 = 1f;
                    else if (predictedClass == 1) p1 = 1f;
                    else p2 = 1f;
                }

                float confidence = Math.Max(p0, Math.Max(p1, p2));
                var recommendation = (ClinicalRecommendation)predictedClass;

                // Rule-based decision from NASCET
                float nascetMax = fv.Length >= 5 ? fv[4] : 0f; // NascentMax is 5th entry (0-based index 4)
                ClinicalRecommendation ruleDecision = nascetMax >= 70f
                    ? ClinicalRecommendation.Surgery
                    : nascetMax >= 50f
                        ? ClinicalRecommendation.Medical
                        : ClinicalRecommendation.Surveillance;

                bool isHighRisk = (p2 > 0.7f) || (nascetMax >= 70f);
                bool requiresUrgentReview = recommendation != ruleDecision;

                // Top factors heuristic
                var factors = new List<string>();
                if (nascetMax >= 70f) factors.Add($"Severe stenosis ({nascetMax:F0}%)");
                else if (nascetMax >= 50f) factors.Add($"Moderate stenosis ({nascetMax:F0}%)");
                if (fv[15] > 0.5f) factors.Add("Symptomatic patient"); // Symptomatic index = 15 (0-based)
                if (fv[10] > 200f) factors.Add($"High plaque volume ({fv[10]:F0} mm³)");

                if (factors.Count == 0) factors.Add("Low stenosis severity");

                string justification = recommendation switch
                {
                    ClinicalRecommendation.Surgery => "Surgical intervention recommended due to high NASCET or high surgical probability.",
                    ClinicalRecommendation.Medical  => "Medical therapy recommended; optimise risk factors and follow-up.",
                    _                               => "Ultrasound surveillance recommended; low NASCET and low surgical probability."
                };

                return new ClinicalPrediction
                {
                    RecommendedDecision = recommendation,
                    Confidence = confidence,
                    ProbabilitySurveillance = p0,
                    ProbabilityMedical = p1,
                    ProbabilitySurgery = p2,
                    TopInfluencingFactors = factors.Take(3).ToList(),
                    ClinicalJustification = justification,
                    IsHighRisk = isHighRisk,
                    RequiresUrgentReview = requiresUrgentReview
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Attempts to map a metadata feature name (often snake_case e.g. "nascet_left_internal")
        /// to a PropertyInfo in the ClinicalPredictorInput type. Several heuristics are used.
        /// </summary>
        private static PropertyInfo? FindPropertyForFeature(Type inputType, string featureName)
        {
            if (inputType == null || string.IsNullOrWhiteSpace(featureName))
                return null;

            // 1) direct property name
            var prop = inputType.GetProperty(featureName, BindingFlags.Public | BindingFlags.Instance)
                       ?? inputType.GetProperty(featureName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop != null) return prop;

            // 2) snake_case -> PascalCase
            string pascal = string.Concat(featureName.Split(new[] { '_', '-' }, StringSplitOptions.RemoveEmptyEntries)
                                                    .Select(s => char.ToUpperInvariant(s[0]) + (s.Length > 1 ? s.Substring(1) : string.Empty)));
            prop = inputType.GetProperty(pascal, BindingFlags.Public | BindingFlags.Instance)
                   ?? inputType.GetProperty(pascal, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop != null) return prop;

            // 3) correct common misspelling nascet -> nascent
            if (featureName.IndexOf("nascet", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var corrected = featureName.Replace("nascet", "nascent", StringComparison.OrdinalIgnoreCase);
                prop = inputType.GetProperty(corrected, BindingFlags.Public | BindingFlags.Instance)
                       ?? inputType.GetProperty(corrected, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop != null) return prop;

                string pascalCorrected = string.Concat(corrected.Split(new[] { '_', '-' }, StringSplitOptions.RemoveEmptyEntries)
                                                               .Select(s => char.ToUpperInvariant(s[0]) + (s.Length > 1 ? s.Substring(1) : string.Empty)));
                prop = inputType.GetProperty(pascalCorrected, BindingFlags.Public | BindingFlags.Instance)
                       ?? inputType.GetProperty(pascalCorrected, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (prop != null) return prop;
            }

            // 4) last resort: remove underscores
            var compact = featureName.Replace("_", string.Empty);
            prop = inputType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(p => string.Equals(p.Name, compact, StringComparison.OrdinalIgnoreCase));
            if (prop != null) return prop;

            return null;
        }

        /// <summary>
        /// Extracts 22 clinical features from a PatientReport and ClinicalMetadata and returns a ClinicalPredictorInput.
        /// This method tolerates missing fields and returns sensible defaults.
        /// </summary>
        public ClinicalPredictorInput ExtractFeaturesFromReport(PatientReport report, ClinicalMetadata metadata)
        {
            float nascetLC = 0f, nascetRC = 0f, nascetLI = 0f, nascetRI = 0f;
            float calcLeft = 0f, calcRight = 0f;
            float sumDensity = 0f, maxDensity = 0f;
            int maxGrade = 0, countDensity = 0;

            if (report?.StenosisFindings != null)
            {
                foreach (var item in report.StenosisFindings)
                {
                    if (item == null) continue;
                    string jsonText = JsonSerializer.Serialize(item);
                    using var doc = JsonDocument.Parse(jsonText);
                    var el = doc.RootElement;

                    string side = TryGetString(el, "side", "Side") ?? "";
                    string type = TryGetString(el, "type", "Segment") ?? "";
                    int label = TryGetInt(el, "label", "Label");

                    float nascet = TryGetFloat(el, "nascet_percent", "NASCETPercent", "StenosisPercent");
                    float vol = TryGetFloat(el, "calcification_volume_mm3", "VolumeMm3", "CalcifiedVolumeMm3", "TotalPlaqueVolumeMm3");
                    float meanHu = TryGetFloat(el, "calcification_density_mean_hu", "DensityMeanHu", "MeanPlaqueHu");
                    float maxHu = TryGetFloat(el, "calcification_density_max_hu", "DensityMaxHu", "MaxPlaqueHu");

                    string grade = TryGetString(el, "grade", "Grade") ?? "";
                    int gradeVal = grade.ToLowerInvariant() switch
                    {
                        "occlusion" => 4,
                        "severe" => 3,
                        "moderate" => 2,
                        "mild" => 1,
                        _ => nascet >= 90f ? 4 : nascet >= 70f ? 3 : nascet >= 50f ? 2 : nascet >= 30f ? 1 : 0
                    };
                    maxGrade = Math.Max(maxGrade, gradeVal);

                    if (meanHu > 0) { sumDensity += meanHu; countDensity++; }
                    maxDensity = Math.Max(maxDensity, maxHu);

                    bool isLeft = side.Equals("left", StringComparison.OrdinalIgnoreCase) || label == 1 || label == 3;
                    bool isRight = side.Equals("right", StringComparison.OrdinalIgnoreCase) || label == 2 || label == 4;
                    bool isCommon = type.Equals("common", StringComparison.OrdinalIgnoreCase) || label == 1 || label == 2;
                    bool isInternal = type.Equals("internal", StringComparison.OrdinalIgnoreCase) || label == 3 || label == 4;

                    if (isLeft && isCommon) nascetLC = nascet;
                    else if (isRight && isCommon) nascetRC = nascet;
                    else if (isLeft && isInternal) nascetLI = nascet;
                    else if (isRight && isInternal) nascetRI = nascet;

                    if (isLeft) calcLeft += vol;
                    if (isRight) calcRight += vol;
                }
            }

            float nascetMax = Math.Max(Math.Max(nascetLC, nascetRC), Math.Max(nascetLI, nascetRI));
            float nascetMean = (nascetLC + nascetRC + nascetLI + nascetRI) / 4f;
            float nascetAsym = Math.Abs(Math.Max(nascetLC, nascetLI) - Math.Max(nascetRC, nascetRI));
            float calcTotal = calcLeft + calcRight;
            float calcAsym = calcTotal > 0 ? Math.Abs(calcLeft - calcRight) / calcTotal * 100f : 0f;
            float avgDensity = countDensity > 0 ? sumDensity / countDensity : 0f;

            float symptomatic = metadata?.Symptomatic == true ? 1f : 0f;
            float age = metadata?.Age ?? 0f;
            float sexEnc = metadata?.Sex?.Equals("M", StringComparison.OrdinalIgnoreCase) == true ? 1f : 0f;
            float htn = metadata?.Hypertension == true ? 1f : 0f;
            float db = metadata?.Diabetes == true ? 1f : 0f;
            float smk = metadata?.Smoking == true ? 1f : 0f;

            float riskScore = (nascetMax * 0.4f) + (symptomatic * 30f) + (calcTotal * 0.01f)
                            + (age * 0.2f) + (htn * 5f) + (db * 3f) + (smk * 2f);

            return new ClinicalPredictorInput
            {
                NascentLeftCommon = nascetLC,
                NascentRightCommon = nascetRC,
                NascentLeftInternal = nascetLI,
                NascentRightInternal = nascetRI,
                NascentMax = nascetMax,
                NascentMean = nascetMean,
                NascentAsymmetry = nascetAsym,
                CalcVolLeftMm3 = calcLeft,
                CalcVolRightMm3 = calcRight,
                CalcVolTotalMm3 = calcTotal,
                CalcVolAsymmetry = calcAsym,
                CalcDensityMeanHu = avgDensity,
                CalcDensityMaxHu = maxDensity,
                GradeMaxEncoded = maxGrade,
                BilateralSevere = (nascetLI >= 70f && nascetRI >= 70f) ? 1f : 0f,
                Symptomatic = symptomatic,
                Age = age,
                SexEncoded = sexEnc,
                Hypertension = htn,
                Diabetes = db,
                Smoking = smk,
                RiskScore = riskScore
            };
        }

        /// <summary>Releases native resources.</summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                _session?.Dispose();
                _session = null;
                _disposed = true;
            }
        }

        private void TryLoadMetadata()
        {
            try
            {
                var candidatePaths = new[]
                {
                    _metadataPath,
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "clinical_predictor_metadata.json"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "clinical_predictor_metadata.json"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "models", "clinical_predictor_metadata.json"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "models", "clinical_predictor_metadata.json"),
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "models", "clinical_predictor_metadata.json"),
                    Path.Combine(Directory.GetCurrentDirectory(), "models", "clinical_predictor_metadata.json")
                };

                string? resolved = candidatePaths.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
                if (resolved == null) return;

                string raw = File.ReadAllText(resolved);
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                if (root.TryGetProperty("input_tensor_name", out var inName))
                    _inputTensorName = inName.GetString() ?? _inputTensorName;
                if (root.TryGetProperty("output_label_tensor_name", out var outLabel))
                    _outputLabelName = outLabel.GetString() ?? _outputLabelName;
                if (root.TryGetProperty("output_proba_tensor_name", out var outProba))
                    _outputProbaName = outProba.GetString() ?? _outputProbaName;

                if (root.TryGetProperty("feature_names", out var feat) && feat.ValueKind == JsonValueKind.Array)
                {
                    _featureNames = feat.EnumerateArray()
                                        .Select(e => e.GetString() ?? string.Empty)
                                        .Where(s => !string.IsNullOrWhiteSpace(s))
                                        .ToList();
                }
            }
            catch
            {
                _featureNames = new();
            }

            if (string.IsNullOrWhiteSpace(_inputTensorName)) _inputTensorName = "float_input";
            if (string.IsNullOrWhiteSpace(_outputLabelName)) _outputLabelName = "output_label";
            if (string.IsNullOrWhiteSpace(_outputProbaName)) _outputProbaName = "output_probability";
        }

        private void TryLoadSession()
        {
            try
            {
                string? resolvedPath = null;
                if (_isExplicitPath)
                {
                    if (!string.IsNullOrWhiteSpace(_modelPath) && File.Exists(_modelPath))
                        resolvedPath = _modelPath;
                }
                else
                {
                    var candidatePaths = new[]
                    {
                        _modelPath,
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "clinical_predictor.onnx"),
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "clinical_predictor.onnx"),
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "models", "clinical_predictor.onnx"),
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "models", "clinical_predictor.onnx"),
                        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "models", "clinical_predictor.onnx"),
                        Path.Combine(Directory.GetCurrentDirectory(), "models", "clinical_predictor.onnx")
                    };
                    resolvedPath = candidatePaths.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
                }

                if (resolvedPath == null)
                {
                    Log($"[ClinicalPredictor] Model file not found: {_modelPath}");
                    _session = null;
                    return;
                }

                var options = new SessionOptions();
                options.LogVerbosityLevel = 0;
                _session = new InferenceSession(resolvedPath, options);
                Log($"[ClinicalPredictor] Model loaded: {resolvedPath}");
            }
            catch (Exception ex)
            {
                Log($"[ClinicalPredictor] Failed to load model: {ex.Message}");
                _session = null;
            }
        }

        // --- JSON helpers ---
        private static string? TryGetString(JsonElement el, params string[] keys)
        {
            foreach (var k in keys)
                if (el.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.String)
                    return p.GetString();
            return null;
        }

        private static int TryGetInt(JsonElement el, params string[] keys)
        {
            foreach (var k in keys)
                if (el.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.Number)
                    return p.GetInt32();
            return 0;
        }

        private static float TryGetFloat(JsonElement el, params string[] keys)
        {
            foreach (var k in keys)
                if (el.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.Number)
                    return (float)p.GetDouble();
            return 0f;
        }

        private static void Log(string message)
        {
            Console.WriteLine(message);
            System.Diagnostics.Debug.WriteLine(message);
        }
    }
}
