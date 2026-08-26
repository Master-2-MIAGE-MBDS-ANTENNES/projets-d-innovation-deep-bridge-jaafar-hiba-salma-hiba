using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using DeepBridge.Core.Models;
using DeepBridge.Core.Services;

namespace DeepBridge.AI
{
    // ──────────────────────────────────────────────────────────────────────────
    // Data model classes
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>22-feature input vector for the clinical predictor ONNX model.</summary>
    public class ClinicalPredictorInput
    {
        // Feature order MUST exactly match the 22-element Python training vector.
        public float NascentLeftCommon    { get; set; }
        public float NascentRightCommon   { get; set; }
        public float NascentLeftInternal  { get; set; }
        public float NascentRightInternal { get; set; }
        public float NascentMax           { get; set; }
        public float NascentMean          { get; set; }
        public float NascentAsymmetry     { get; set; }
        public float CalcVolLeftMm3       { get; set; }
        public float CalcVolRightMm3      { get; set; }
        public float CalcVolTotalMm3      { get; set; }
        public float CalcVolAsymmetry     { get; set; }
        public float CalcDensityMeanHu    { get; set; }
        public float CalcDensityMaxHu     { get; set; }
        public float GradeMaxEncoded      { get; set; }
        public float BilateralSevere      { get; set; }
        public float Symptomatic          { get; set; }
        public float Age                  { get; set; }
        public float SexEncoded           { get; set; }
        public float Hypertension         { get; set; }
        public float Diabetes             { get; set; }
        public float Smoking              { get; set; }
        public float RiskScore            { get; set; }
    }

    /// <summary>Clinical prediction output from the ONNX model.</summary>
    public class ClinicalPrediction
    {
        public ClinicalRecommendation RecommendedDecision  { get; set; }
        public float  Confidence                           { get; set; }
        public float  ProbabilitySurveillance              { get; set; }
        public float  ProbabilityMedical                   { get; set; }
        public float  ProbabilitySurgery                   { get; set; }
        public bool   IsHighRisk                           { get; set; }
        public bool   RequiresUrgentReview                 { get; set; }
        public List<string> TopInfluencingFactors          { get; set; } = new();
        public string ClinicalJustification                { get; set; } = string.Empty;
        public string ModelType                            { get; set; } = "unknown";
        public string PredictionDate                       { get; set; } = DateTime.UtcNow.ToString("o");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Main service class
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Loads <c>clinical_predictor.onnx</c> and runs calibrated XGBoost inference
    /// via ONNX Runtime to produce a <see cref="ClinicalPrediction"/>.
    /// </summary>
    public sealed class ClinicalPredictor : IDisposable
    {
        private InferenceSession? _session;
        private string _inputTensorName  = "float_input";
        private string _outputLabelName  = "output_label";
        private string _outputProbaName  = "output_probability";
        private string _modelType        = "unknown";

        // ── Constructors ──────────────────────────────────────────────────────

        public ClinicalPredictor()
            : this(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "clinical_predictor.onnx"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "clinical_predictor_metadata.json"))
        { }

        public ClinicalPredictor(string modelPath, string metadataPath)
        {
            InitSession(modelPath, metadataPath);
        }

        // ── Initialisation ────────────────────────────────────────────────────

        private void InitSession(string modelPath, string metadataPath)
        {
            modelPath = ResolveModelPath(modelPath);
            metadataPath = ResolveModelPath(metadataPath);
            try
            {
                // 1. Parse metadata (tensor names etc.)
                if (File.Exists(metadataPath))
                {
                    string raw = File.ReadAllText(metadataPath);
                    using var doc = JsonDocument.Parse(raw);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("input_tensor_name",        out var p1)) _inputTensorName = p1.GetString() ?? _inputTensorName;
                    if (root.TryGetProperty("output_label_tensor_name", out var p2)) _outputLabelName = p2.GetString() ?? _outputLabelName;
                    if (root.TryGetProperty("output_proba_tensor_name", out var p3)) _outputProbaName = p3.GetString() ?? _outputProbaName;
                    if (root.TryGetProperty("model_type",               out var p4)) _modelType       = p4.GetString() ?? _modelType;
                }

                // 2. Load ONNX model
                if (File.Exists(modelPath))
                {
                    _session = new InferenceSession(modelPath);
                }
            }
            catch
            {
                _session = null;
            }
        }

        // ── Public API ────────────────────────────────────────────────────────

        public bool IsModelAvailable() => _session != null;

        /// <summary>
        /// Runs ONNX inference and returns a <see cref="ClinicalPrediction"/>,
        /// or <c>null</c> if the model is unavailable or inference fails.
        /// Never throws.
        /// </summary>
        public ClinicalPrediction? Predict(ClinicalPredictorInput input)
        {
            if (_session == null || input == null)
                return null;

            try
            {
                // Build the 22-element float tensor in the canonical feature order
                float[] fv = new float[]
                {
                    input.NascentLeftCommon,
                    input.NascentRightCommon,
                    input.NascentLeftInternal,
                    input.NascentRightInternal,
                    input.NascentMax,
                    input.NascentMean,
                    input.NascentAsymmetry,
                    input.CalcVolLeftMm3,
                    input.CalcVolRightMm3,
                    input.CalcVolTotalMm3,
                    input.CalcVolAsymmetry,
                    input.CalcDensityMeanHu,
                    input.CalcDensityMaxHu,
                    input.GradeMaxEncoded,
                    input.BilateralSevere,
                    input.Symptomatic,
                    input.Age,
                    input.SexEncoded,
                    input.Hypertension,
                    input.Diabetes,
                    input.Smoking,
                    input.RiskScore
                };

                var tensor = new DenseTensor<float>(fv, new[] { 1, 22 });
                var namedInputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor(_inputTensorName, tensor)
                };

                // ── 1. Fetch predicted class label ────────────────────────────
                long predictedClass = 0;
                using (var labelOut = _session.Run(namedInputs, new[] { _outputLabelName }))
                {
                    predictedClass = labelOut.First().AsTensor<long>().First();
                }

                // ── 2. Fetch calibrated probabilities ─────────────────────────
                // ONNX output type: seq(map(int64, tensor(float)))
                // C# OnnxRuntime exposes this as IEnumerable<IDictionary<long, float>>
                float p0 = 0f, p1 = 0f, p2 = 0f;
                using (var probaOut = _session.Run(namedInputs, new[] { _outputProbaName }))
                {
                    var probaValue = probaOut.First();
                    try
                    {
                        // Primary path: ZipMap → seq(map(int64, tensor(float)))
                        // C# OnnxRuntime exposes this as IEnumerable<NamedOnnxValue>;
                        // each NamedOnnxValue wraps a map and can be read via AsDictionary<long,float>().
                        var sequence = probaValue.AsEnumerable<NamedOnnxValue>().ToList();
                        if (sequence.Count > 0)
                        {
                            var d = sequence[0].AsDictionary<long, float>();
                            d.TryGetValue(0L, out p0);
                            d.TryGetValue(1L, out p1);
                            d.TryGetValue(2L, out p2);
                        }
                    }
                    catch
                    {
                        try
                        {
                            // Fallback A: legacy API — IEnumerable<IDictionary<long, float>>
                            var dicts = probaValue.AsEnumerable<IDictionary<long, float>>().ToList();
                            if (dicts.Count > 0)
                            {
                                var d = dicts[0];
                                d.TryGetValue(0L, out p0);
                                d.TryGetValue(1L, out p1);
                                d.TryGetValue(2L, out p2);
                            }
                        }
                        catch
                        {
                            // Fallback B: flat float tensor [1, 3]
                            try
                            {
                                var flat = probaValue.AsTensor<float>().ToArray();
                                if (flat.Length >= 3) { p0 = flat[0]; p1 = flat[1]; p2 = flat[2]; }
                            }
                            catch { /* keep zeros */ }
                        }
                    }
                }

                // ── 3. Build result object ─────────────────────────────────────
                float confidence       = Math.Max(p0, Math.Max(p1, p2));
                var   recommendation   = (ClinicalRecommendation)predictedClass;

                bool isHighRisk    = recommendation == ClinicalRecommendation.Surgery
                                  || (recommendation != ClinicalRecommendation.Surveillance && confidence > 0.70f)
                                  || input.NascentMax >= 70f;
                bool urgentReview  = recommendation == ClinicalRecommendation.Surgery
                                  && input.Symptomatic > 0.5f;

                var factors = new List<string>();
                if      (input.NascentMax >= 70f)  factors.Add($"Severe stenosis ({input.NascentMax:F0}%)");
                else if (input.NascentMax >= 50f)  factors.Add($"Moderate stenosis ({input.NascentMax:F0}%)");
                if (input.Symptomatic > 0.5f)      factors.Add("Symptomatic patient");
                if (input.CalcVolTotalMm3 > 200f)  factors.Add($"High plaque volume ({input.CalcVolTotalMm3:F0} mm³)");
                if (factors.Count == 0)             factors.Add("Low stenosis severity");

                string justification = recommendation switch
                {
                    ClinicalRecommendation.Surgery => "Surgical intervention recommended due to severe stenosis or high symptom burden.",
                    ClinicalRecommendation.Medical => "Optimal medical therapy recommended with routine follow-up.",
                    _                              => "Regular ultrasound surveillance recommended."
                };

                return new ClinicalPrediction
                {
                    RecommendedDecision  = recommendation,
                    Confidence           = confidence,
                    ProbabilitySurveillance = p0,
                    ProbabilityMedical   = p1,
                    ProbabilitySurgery   = p2,
                    IsHighRisk           = isHighRisk,
                    RequiresUrgentReview = urgentReview,
                    TopInfluencingFactors = factors,
                    ClinicalJustification = justification,
                    ModelType            = _modelType,
                    PredictionDate       = DateTime.UtcNow.ToString("o")
                };
            }
            catch
            {
                // Graceful degradation: any runtime exception → null
                return null;
            }
        }

        /// <summary>
        /// Extracts 22 clinical features from a JSON-serialised carotid report and
        /// a patient's clinical metadata, producing a <see cref="ClinicalPredictorInput"/>.
        /// </summary>
        public ClinicalPredictorInput ExtractFeaturesFromReport(
            PatientReport report, ClinicalMetadata metadata)
        {
            float nascetLC = 0f, nascetRC = 0f, nascetLI = 0f, nascetRI = 0f;
            float calcLeft = 0f, calcRight = 0f;
            float sumDensity = 0f, maxDensity = 0f;
            int   maxGrade = 0, countDensity = 0;

            if (report?.StenosisFindings != null)
            {
                foreach (var item in report.StenosisFindings)
                {
                    if (item == null) continue;

                    // Re-serialise so we can use JsonDocument regardless of the
                    // underlying object type (JsonElement, anonymous, etc.)
                    string jsonText = JsonSerializer.Serialize(item);
                    using var doc = JsonDocument.Parse(jsonText);
                    var el = doc.RootElement;

                    string side  = GetString(el, "side",  "Side")  ?? "";
                    string type  = GetString(el, "type",  "Segment") ?? "";
                    int    label = GetInt(el, "label", "Label");

                    float nascet  = GetFloat(el, "nascet_percent", "NASCETPercent", "StenosisPercent");
                    float vol     = GetFloat(el, "calcification_volume_mm3", "VolumeMm3");
                    float meanHu  = GetFloat(el, "calcification_density_mean_hu", "DensityMeanHu");
                    float maxHu   = GetFloat(el, "calcification_density_max_hu",  "DensityMaxHu");

                    string grade  = GetString(el, "grade", "Grade") ?? "";
                    int gradeVal  = grade.ToLowerInvariant() switch
                    {
                        "occlusion" => 4,
                        "severe"    => 3,
                        "moderate"  => 2,
                        "mild"      => 1,
                        _           => nascet >= 90f ? 4 : nascet >= 70f ? 3 : nascet >= 50f ? 2 : nascet >= 30f ? 1 : 0
                    };
                    maxGrade = Math.Max(maxGrade, gradeVal);

                    if (meanHu > 0) { sumDensity += meanHu; countDensity++; }
                    maxDensity = Math.Max(maxDensity, maxHu);

                    bool isLeft     = side.Equals("left",     StringComparison.OrdinalIgnoreCase) || label == 1 || label == 3;
                    bool isRight    = side.Equals("right",    StringComparison.OrdinalIgnoreCase) || label == 2 || label == 4;
                    bool isCommon   = type.Equals("common",   StringComparison.OrdinalIgnoreCase) || label == 1 || label == 2;
                    bool isInternal = type.Equals("internal", StringComparison.OrdinalIgnoreCase) || label == 3 || label == 4;

                    if      (isLeft  && isCommon)   nascetLC = nascet;
                    else if (isRight && isCommon)   nascetRC = nascet;
                    else if (isLeft  && isInternal) nascetLI = nascet;
                    else if (isRight && isInternal) nascetRI = nascet;

                    if (isLeft)  calcLeft  += vol;
                    if (isRight) calcRight += vol;
                }
            }

            float nascetMax       = Math.Max(Math.Max(nascetLC, nascetRC), Math.Max(nascetLI, nascetRI));
            float nascetMean      = (nascetLC + nascetRC + nascetLI + nascetRI) / 4f;
            float nascetAsym      = Math.Abs(Math.Max(nascetLC, nascetLI) - Math.Max(nascetRC, nascetRI));
            float calcTotal       = calcLeft + calcRight;
            float calcAsym        = calcTotal > 0 ? Math.Abs(calcLeft - calcRight) / calcTotal * 100f : 0f;
            float avgDensity      = countDensity > 0 ? sumDensity / countDensity : 0f;

            float symptomatic     = metadata?.Symptomatic == true ? 1f : 0f;
            float age             = metadata?.Age ?? 0f;
            float sexEnc          = metadata?.Sex?.Equals("M", StringComparison.OrdinalIgnoreCase) == true ? 1f : 0f;
            float htn             = metadata?.Hypertension == true ? 1f : 0f;
            float db              = metadata?.Diabetes     == true ? 1f : 0f;
            float smk             = metadata?.Smoking      == true ? 1f : 0f;
            float riskScore       = (nascetMax * 0.4f) + (symptomatic * 30f) + (calcTotal * 0.01f)
                                  + (age * 0.2f) + (htn * 5f) + (db * 3f) + (smk * 2f);

            return new ClinicalPredictorInput
            {
                NascentLeftCommon    = nascetLC,
                NascentRightCommon   = nascetRC,
                NascentLeftInternal  = nascetLI,
                NascentRightInternal = nascetRI,
                NascentMax           = nascetMax,
                NascentMean          = nascetMean,
                NascentAsymmetry     = nascetAsym,
                CalcVolLeftMm3       = calcLeft,
                CalcVolRightMm3      = calcRight,
                CalcVolTotalMm3      = calcTotal,
                CalcVolAsymmetry     = calcAsym,
                CalcDensityMeanHu    = avgDensity,
                CalcDensityMaxHu     = maxDensity,
                GradeMaxEncoded      = maxGrade,
                BilateralSevere      = (nascetLI >= 70f && nascetRI >= 70f) ? 1f : 0f,
                Symptomatic          = symptomatic,
                Age                  = age,
                SexEncoded           = sexEnc,
                Hypertension         = htn,
                Diabetes             = db,
                Smoking              = smk,
                RiskScore            = riskScore
            };
        }

        // ── Private helpers ───────────────────────────────────────────────────

        private static string? GetString(JsonElement el, params string[] keys)
        {
            foreach (var k in keys)
                if (el.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.String)
                    return p.GetString();
            return null;
        }

        private static int GetInt(JsonElement el, params string[] keys)
        {
            foreach (var k in keys)
                if (el.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.Number)
                    return p.GetInt32();
            return 0;
        }

        private static float GetFloat(JsonElement el, params string[] keys)
        {
            foreach (var k in keys)
                if (el.TryGetProperty(k, out var p) && p.ValueKind == JsonValueKind.Number)
                    return (float)p.GetDouble();
            return 0f;
        }

        private static string ResolveModelPath(string path)
        {
            if (File.Exists(path)) return path;

            string fileName = Path.GetFileName(path);
            var candidates = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", fileName),
                Path.Combine(Directory.GetCurrentDirectory(), fileName),
                Path.Combine(Directory.GetCurrentDirectory(), "models", fileName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "models", fileName),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "models", fileName),
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }

            return path;
        }

        // ── IDisposable ───────────────────────────────────────────────────────

        public void Dispose()
        {
            _session?.Dispose();
            _session = null;
        }
    }
}
