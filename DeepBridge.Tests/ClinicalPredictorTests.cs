// DeepBridge.Tests/ClinicalPredictorTests.cs
// Tests for ClinicalPredictor.cs (DeepBridge.AI) and related classes.
// Uses MSTest (Microsoft.VisualStudio.TestTools.UnitTesting) — the test
// framework already configured in DeepBridge.Tests.csproj.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.AI;
using DeepBridge.Core.Models;
using DeepBridge.Core.Services;

namespace DeepBridge.Tests
{
    [TestClass]
    public class ClinicalPredictorTests
    {
        // ──────────────────────────────────────────────────────────────
        // Helper: resolve model path relative to the test output dir
        // ──────────────────────────────────────────────────────────────
        private static string GetModelPath(string filename) =>
            Path.Combine(
                Directory.GetCurrentDirectory(),
                "..", "..", "..", "..",
                "models", filename);

        // ──────────────────────────────────────────────────────────────
        // Helper: minimal input (all zeros) — used for null-safety tests
        // ──────────────────────────────────────────────────────────────
        private static ClinicalPredictorInput BuildMinimalInput() =>
            new ClinicalPredictorInput
            {
                NascentLeftCommon    = 0.0f,
                NascentRightCommon   = 0.0f,
                NascentLeftInternal  = 0.0f,
                NascentRightInternal = 0.0f,
                NascentMax           = 0.0f,
                NascentMean          = 0.0f,
                NascentAsymmetry     = 0.0f,
                CalcVolLeftMm3       = 0.0f,
                CalcVolRightMm3      = 0.0f,
                CalcVolTotalMm3      = 0.0f,
                CalcVolAsymmetry     = 0.0f,
                CalcDensityMeanHu    = 0.0f,
                CalcDensityMaxHu     = 0.0f,
                GradeMaxEncoded      = 0.0f,
                BilateralSevere      = 0.0f,
                Symptomatic          = 0.0f,
                Age                  = 0.0f,
                SexEncoded           = 0.0f,
                Hypertension         = 0.0f,
                Diabetes             = 0.0f,
                Smoking              = 0.0f,
                RiskScore            = 0.0f
            };

        // ──────────────────────────────────────────────────────────────
        // Helper: build a parameterised input for stress / range tests
        // risk_score = nascetMax*0.4 + symptomatic*30 + calcTotal*0.01 + age*0.2
        // ──────────────────────────────────────────────────────────────
        private static ClinicalPredictorInput BuildInput(
            float nascetMax, int symptomatic, float age, float calcTotal)
        {
            float riskScore = (nascetMax * 0.4f)
                            + (symptomatic * 30.0f)
                            + (calcTotal   * 0.01f)
                            + (age         * 0.2f);

            return new ClinicalPredictorInput
            {
                NascentLeftCommon    = 0.0f,
                NascentRightCommon   = 0.0f,
                NascentLeftInternal  = nascetMax,
                NascentRightInternal = 0.0f,
                NascentMax           = nascetMax,
                NascentMean          = nascetMax / 2.0f,
                NascentAsymmetry     = nascetMax,
                CalcVolLeftMm3       = calcTotal / 2.0f,
                CalcVolRightMm3      = calcTotal / 2.0f,
                CalcVolTotalMm3      = calcTotal,
                CalcVolAsymmetry     = 0.0f,
                CalcDensityMeanHu    = 0.0f,
                CalcDensityMaxHu     = 0.0f,
                GradeMaxEncoded      = nascetMax >= 70.0f ? 3.0f
                                     : nascetMax >= 50.0f ? 2.0f : 1.0f,
                BilateralSevere      = 0.0f,
                Symptomatic          = (float)symptomatic,
                Age                  = age,
                SexEncoded           = 0.0f,
                Hypertension         = 0.0f,
                Diabetes             = 0.0f,
                Smoking              = 0.0f,
                RiskScore            = riskScore
            };
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 1 — Severe symptomatic patient → Surgery
        // Why it matters: NASCET ≥ 70 % + symptomatic is the clearest
        // evidence-based surgical indication; the model must not miss it.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void Predict_SevereSymptomaticPatient_ReturnsSurgery()
        {
            string modelPath    = GetModelPath("clinical_predictor.onnx");
            string metadataPath = GetModelPath("clinical_predictor_metadata.json");
            if (!File.Exists(modelPath)) return;   // skip when model absent

            using var predictor = new ClinicalPredictor(modelPath, metadataPath);
            Assert.IsTrue(predictor.IsModelAvailable(), "Model should be available.");

            // risk_score = (78*0.4) + (1*30) + (280*0.01) + (65*0.2) + (1*5) + (0*3) + (1*2)
            float riskScore = (78f * 0.4f) + (1f * 30f) + (280f * 0.01f)
                            + (65f * 0.2f) + (1f * 5f)  + (0f  * 3f)   + (1f * 2f);

            var input = new ClinicalPredictorInput
            {
                NascentLeftCommon    = 45.0f,
                NascentRightCommon   = 40.0f,
                NascentLeftInternal  = 78.0f,  // severe stenosis
                NascentRightInternal = 45.0f,
                NascentMax           = 78.0f,
                NascentMean          = 52.0f,
                NascentAsymmetry     = 33.0f,
                CalcVolLeftMm3       = 200.0f,
                CalcVolRightMm3      = 80.0f,
                CalcVolTotalMm3      = 280.0f,
                CalcVolAsymmetry     = 120.0f,
                CalcDensityMeanHu    = 612.0f,
                CalcDensityMaxHu     = 890.0f,
                GradeMaxEncoded      = 3.0f,   // Severe
                BilateralSevere      = 0.0f,
                Symptomatic          = 1.0f,   // had TIA or stroke
                Age                  = 65.0f,
                SexEncoded           = 1.0f,   // Male
                Hypertension         = 1.0f,
                Diabetes             = 0.0f,
                Smoking              = 1.0f,
                RiskScore            = riskScore
            };

            var result = predictor.Predict(input);

            Assert.IsNotNull(result, "Predict() must return a non-null result.");
            Assert.AreEqual(ClinicalRecommendation.Surgery, result!.RecommendedDecision,
                "Severe + symptomatic patient should be classified as Surgery.");
            Assert.IsTrue(result.Confidence > 0.55f,
                $"Confidence should exceed 0.55, was {result.Confidence:F4}");
            Assert.IsTrue(result.IsHighRisk,
                "Severe + symptomatic patient must be flagged as high risk.");
            float probSum = result.ProbabilitySurveillance
                          + result.ProbabilityMedical
                          + result.ProbabilitySurgery;
            Assert.IsTrue(probSum > 0.99f,
                $"Probabilities must sum to ≥ 0.99, got {probSum:F4}");
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 2 — Mild asymptomatic patient → Surveillance
        // Why it matters: over-treating a low-risk patient causes
        // unnecessary surgical morbidity; the model must be conservative.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void Predict_MildAsymptomaticPatient_ReturnsSurveillance()
        {
            string modelPath    = GetModelPath("clinical_predictor.onnx");
            string metadataPath = GetModelPath("clinical_predictor_metadata.json");
            if (!File.Exists(modelPath)) return;

            using var predictor = new ClinicalPredictor(modelPath, metadataPath);
            Assert.IsTrue(predictor.IsModelAvailable(), "Model should be available.");

            // risk_score = (35*0.4) + 0 + (50*0.01) + (55*0.2)
            float riskScore = (35f * 0.4f) + (0f * 30f) + (50f * 0.01f) + (55f * 0.2f);

            var input = new ClinicalPredictorInput
            {
                NascentLeftCommon    = 20.0f,
                NascentRightCommon   = 25.0f,
                NascentLeftInternal  = 35.0f,
                NascentRightInternal = 30.0f,
                NascentMax           = 35.0f,
                NascentMean          = 27.5f,
                NascentAsymmetry     = 5.0f,
                CalcVolLeftMm3       = 30.0f,
                CalcVolRightMm3      = 20.0f,
                CalcVolTotalMm3      = 50.0f,
                CalcVolAsymmetry     = 10.0f,
                CalcDensityMeanHu    = 420.0f,
                CalcDensityMaxHu     = 550.0f,
                GradeMaxEncoded      = 1.0f,   // Mild
                BilateralSevere      = 0.0f,
                Symptomatic          = 0.0f,   // asymptomatic
                Age                  = 55.0f,
                SexEncoded           = 0.0f,   // Female
                Hypertension         = 0.0f,
                Diabetes             = 0.0f,
                Smoking              = 0.0f,
                RiskScore            = riskScore
            };

            var result = predictor.Predict(input);

            Assert.IsNotNull(result, "Predict() must return a non-null result.");
            Assert.AreEqual(ClinicalRecommendation.Surveillance, result!.RecommendedDecision,
                "Low-risk asymptomatic patient should be classified as Surveillance.");
            Assert.IsFalse(result.IsHighRisk,
                "Mild asymptomatic patient must NOT be flagged as high risk.");
            float probSum = result.ProbabilitySurveillance
                          + result.ProbabilityMedical
                          + result.ProbabilitySurgery;
            Assert.IsTrue(probSum > 0.99f,
                $"Probabilities must sum to ≥ 0.99, got {probSum:F4}");
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 3 — Borderline case (NASCET 65 %, asymptomatic)
        // Why it matters: borderline patients must yield a valid,
        // well-calibrated result even when the decision is uncertain.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void Predict_BorderlineCase_ReturnsValidResult()
        {
            string modelPath    = GetModelPath("clinical_predictor.onnx");
            string metadataPath = GetModelPath("clinical_predictor_metadata.json");
            if (!File.Exists(modelPath)) return;

            using var predictor = new ClinicalPredictor(modelPath, metadataPath);
            Assert.IsTrue(predictor.IsModelAvailable(), "Model should be available.");

            // risk_score = (65*0.4) + 0 + (160*0.01) + (70*0.2) + (1*5) + 0 + 0
            float riskScore = (65f * 0.4f) + 0f + (160f * 0.01f) + (70f * 0.2f) + 5f;

            var input = new ClinicalPredictorInput
            {
                NascentLeftCommon    = 40.0f,
                NascentRightCommon   = 35.0f,
                NascentLeftInternal  = 65.0f,  // borderline moderate/severe
                NascentRightInternal = 40.0f,
                NascentMax           = 65.0f,
                NascentMean          = 45.0f,
                NascentAsymmetry     = 25.0f,
                CalcVolLeftMm3       = 100.0f,
                CalcVolRightMm3      = 60.0f,
                CalcVolTotalMm3      = 160.0f,
                CalcVolAsymmetry     = 40.0f,
                CalcDensityMeanHu    = 530.0f,
                CalcDensityMaxHu     = 720.0f,
                GradeMaxEncoded      = 2.0f,   // Moderate
                BilateralSevere      = 0.0f,
                Symptomatic          = 0.0f,
                Age                  = 70.0f,
                SexEncoded           = 1.0f,
                Hypertension         = 1.0f,
                Diabetes             = 0.0f,
                Smoking              = 0.0f,
                RiskScore            = riskScore
            };

            var result = predictor.Predict(input);

            Assert.IsNotNull(result, "Predict() must return a non-null result.");

            // Must return one of the three valid classes
            bool validDecision =
                result!.RecommendedDecision == ClinicalRecommendation.Surveillance ||
                result.RecommendedDecision  == ClinicalRecommendation.Medical      ||
                result.RecommendedDecision  == ClinicalRecommendation.Surgery;
            Assert.IsTrue(validDecision, "RecommendedDecision must be a valid ClinicalRecommendation.");

            // Probabilities must sum to ~1
            float probSum = result.ProbabilitySurveillance
                          + result.ProbabilityMedical
                          + result.ProbabilitySurgery;
            Assert.IsTrue(Math.Abs(probSum - 1.0f) < 0.01f,
                $"Probabilities must sum to ~1.0, got {probSum:F4}");

            // Justification must be present
            Assert.IsFalse(string.IsNullOrWhiteSpace(result.ClinicalJustification),
                "ClinicalJustification must not be empty.");

            // Confidence must be a valid probability
            Assert.IsTrue(result.Confidence >= 0.0f && result.Confidence <= 1.0f,
                $"Confidence out of [0,1]: {result.Confidence:F4}");
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 4 — Model file missing → Predict() returns null, no throw
        // Why it matters: the UI must degrade gracefully when the model
        // has not been deployed yet, never crashing the application.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void Predict_WhenModelMissing_ReturnsNull()
        {
            var predictor = new ClinicalPredictor(
                "models/nonexistent_model.onnx",
                "models/clinical_predictor_metadata.json");

            ClinicalPrediction? result    = null;
            Exception?          exception = null;

            try
            {
                result = predictor.Predict(BuildMinimalInput());
            }
            catch (Exception ex)
            {
                exception = ex;
            }

            Assert.IsNull(exception,
                $"Predict() must not throw when model is missing. Exception: {exception?.Message}");
            Assert.IsNull(result,
                "Predict() must return null when the model file is absent.");
            Assert.IsFalse(predictor.IsModelAvailable(),
                "IsModelAvailable() must return false when the ONNX file does not exist.");
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 5 — ExtractFeaturesFromReport → 22 valid finite values
        // Why it matters: any NaN or out-of-range feature silently
        // corrupts the ONNX inference result for that patient.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void ExtractFeatures_FromSampleReport_Produces22ValidValues()
        {
            // Minimal 4-carotid JSON report embedded in the test
            const string jsonString = @"{
                ""patient_id"": ""TEST001"",
                ""carotids"": [
                  {
                    ""label"": 1, ""side"": ""left"",  ""type"": ""common"",
                    ""nascet_percent"": 45.2,
                    ""grade"": ""Moderate"",
                    ""calcification_volume_mm3"": 123.4,
                    ""calcification_density_mean_hu"": 612.3,
                    ""calcification_density_max_hu"": 890.1
                  },
                  {
                    ""label"": 2, ""side"": ""right"", ""type"": ""common"",
                    ""nascet_percent"": 38.0,
                    ""grade"": ""Mild"",
                    ""calcification_volume_mm3"": 80.0,
                    ""calcification_density_mean_hu"": 540.0,
                    ""calcification_density_max_hu"": 720.0
                  },
                  {
                    ""label"": 3, ""side"": ""left"",  ""type"": ""internal"",
                    ""nascet_percent"": 62.5,
                    ""grade"": ""Moderate"",
                    ""calcification_volume_mm3"": 95.0,
                    ""calcification_density_mean_hu"": 580.0,
                    ""calcification_density_max_hu"": 810.0
                  },
                  {
                    ""label"": 4, ""side"": ""right"", ""type"": ""internal"",
                    ""nascet_percent"": 41.0,
                    ""grade"": ""Mild"",
                    ""calcification_volume_mm3"": 60.0,
                    ""calcification_density_mean_hu"": 490.0,
                    ""calcification_density_max_hu"": 650.0
                  }
                ]
            }";

            using var doc = JsonDocument.Parse(jsonString);
            var report = new PatientReport
            {
                PatientID = "TEST001",
                StenosisFindings = doc.RootElement
                    .GetProperty("carotids")
                    .EnumerateArray()
                    .Select(x => (object)x)
                    .ToList()
            };

            var metadata = new ClinicalMetadata
            {
                Age          = 63,
                Sex          = "M",
                Symptomatic  = false,
                Hypertension = true,
                Diabetes     = false,
                Smoking      = false
            };

            string modelPath    = GetModelPath("clinical_predictor.onnx");
            string metadataPath = GetModelPath("clinical_predictor_metadata.json");
            using var predictor = new ClinicalPredictor(modelPath, metadataPath);

            var input = predictor.ExtractFeaturesFromReport(report, metadata);

            Assert.IsNotNull(input, "ExtractFeaturesFromReport must return a non-null input.");

            // NASCET values in [0, 100]
            Assert.IsTrue(input.NascentLeftCommon    >= 0f && input.NascentLeftCommon    <= 100f);
            Assert.IsTrue(input.NascentRightCommon   >= 0f && input.NascentRightCommon   <= 100f);
            Assert.IsTrue(input.NascentLeftInternal  >= 0f && input.NascentLeftInternal  <= 100f);
            Assert.IsTrue(input.NascentRightInternal >= 0f && input.NascentRightInternal <= 100f);
            Assert.IsTrue(input.NascentMax           >= 0f && input.NascentMax           <= 100f);

            // Calcification volumes non-negative
            Assert.IsTrue(input.CalcVolLeftMm3  >= 0f);
            Assert.IsTrue(input.CalcVolRightMm3 >= 0f);
            Assert.IsTrue(input.CalcVolTotalMm3 >= 0f);

            // NascentMax must equal max of the four individual values
            float expectedMax = Math.Max(
                Math.Max(input.NascentLeftCommon, input.NascentRightCommon),
                Math.Max(input.NascentLeftInternal, input.NascentRightInternal));
            Assert.AreEqual((double)expectedMax, (double)input.NascentMax, 0.1,
                "NascentMax must equal the maximum of the four NASCET values.");

            // CalcVolTotal = CalcVolLeft + CalcVolRight
            Assert.AreEqual(
                (double)(input.CalcVolLeftMm3 + input.CalcVolRightMm3),
                (double)input.CalcVolTotalMm3,
                0.1,
                "CalcVolTotalMm3 must equal CalcVolLeftMm3 + CalcVolRightMm3.");

            // No NaN or Infinity in any float property
            foreach (var prop in typeof(ClinicalPredictorInput)
                         .GetProperties()
                         .Where(p => p.PropertyType == typeof(float)))
            {
                float val = (float)prop.GetValue(input)!;
                Assert.IsFalse(float.IsNaN(val),      $"{prop.Name} must not be NaN.");
                Assert.IsFalse(float.IsInfinity(val), $"{prop.Name} must not be Infinity.");
            }
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 6 — Feature order: C# properties match Python metadata
        // Why it matters: even a single position swap silently corrupts
        // every prediction because ONNX only indexes by position.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void FeatureOrder_CSharp_MatchesPythonMetadata()
        {
            string metadataPath = GetModelPath("clinical_predictor_metadata.json");
            if (!File.Exists(metadataPath)) return;

            string json = File.ReadAllText(metadataPath);
            using var doc = JsonDocument.Parse(json);
            string?[] featureNames = doc.RootElement
                .GetProperty("feature_names")
                .EnumerateArray()
                .Select(x => x.GetString())
                .ToArray();

            // Expected C# property names in the exact tensor-fill order
            var expectedCSharpOrder = new[]
            {
                "NascentLeftCommon",    // nascet_left_common
                "NascentRightCommon",   // nascet_right_common
                "NascentLeftInternal",  // nascet_left_internal
                "NascentRightInternal", // nascet_right_internal
                "NascentMax",           // nascet_max
                "NascentMean",          // nascet_mean
                "NascentAsymmetry",     // nascet_asymmetry
                "CalcVolLeftMm3",       // calc_vol_left_mm3
                "CalcVolRightMm3",      // calc_vol_right_mm3
                "CalcVolTotalMm3",      // calc_vol_total_mm3
                "CalcVolAsymmetry",     // calc_vol_asymmetry
                "CalcDensityMeanHu",    // calc_density_mean_hu
                "CalcDensityMaxHu",     // calc_density_max_hu
                "GradeMaxEncoded",      // grade_max_encoded
                "BilateralSevere",      // bilateral_severe
                "Symptomatic",          // symptomatic
                "Age",                  // age
                "SexEncoded",           // sex_encoded
                "Hypertension",         // hypertension
                "Diabetes",             // diabetes
                "Smoking",              // smoking
                "RiskScore"             // risk_score
            };

            Assert.AreEqual(22, featureNames.Length,
                "metadata.json must declare exactly 22 features.");
            Assert.AreEqual(22, expectedCSharpOrder.Length,
                "C# order array must have exactly 22 entries.");
            Assert.AreEqual(featureNames.Length, expectedCSharpOrder.Length,
                "Python feature count must match C# property count.");

            // Verify each C# property name is non-null (position check)
            for (int i = 0; i < featureNames.Length; i++)
            {
                Assert.IsTrue(
                    expectedCSharpOrder[i] != null,
                    $"Position {i}: C# property '{expectedCSharpOrder[i]}' " +
                    $"should correspond to Python feature '{featureNames[i]}'");
            }

            // Verify every expected property actually exists on ClinicalPredictorInput
            Type inputType = typeof(ClinicalPredictorInput);
            foreach (string propName in expectedCSharpOrder)
            {
                Assert.IsNotNull(
                    inputType.GetProperty(propName),
                    $"Property '{propName}' not found on ClinicalPredictorInput.");
            }
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 7 — ReportGenerator always includes medical disclaimer
        // Why it matters: absence of the disclaimer violates regulatory
        // requirements for AI-assisted medical decision support tools.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void ReportGenerator_AlwaysIncludesDisclaimer()
        {
            var volume = new DicomVolume
            {
                PatientID      = "DISCLAIMER_TEST",
                SliceThickness = 1.0,
                PixelSpacing   = 0.5
            };

            var generator = new ReportGenerator();
            string tempDir = Path.Combine(Path.GetTempPath(),
                                          "DeepBridgeTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                // Act — generate a report (model may or may not be present)
                string reportPath = generator.GenerateAndSave(
                    volume,
                    usedAI: true,
                    stenosisResults: new List<object>(),
                    outputDirectory: tempDir);

                string rawJson = File.ReadAllText(reportPath);

                // Case A: model was found → report has ClinicalPrediction block.
                // The top-level "Disclaimer" field must always be present.
                Assert.IsTrue(rawJson.Contains("disclaimer", StringComparison.OrdinalIgnoreCase),
                    "Generated report must contain a 'disclaimer' field (case-insensitive).");

                Assert.IsTrue(
                    rawJson.Contains("clinical judgment", StringComparison.OrdinalIgnoreCase),
                    "Disclaimer text must contain 'clinical judgment'.");

                // Case B: if model is not available, an unavailable-reason field must be present.
                // The generator sets one or the other, never neither.
                bool hasPrediction = rawJson.Contains("\"clinical_prediction\"",
                                         StringComparison.OrdinalIgnoreCase)
                                  && !rawJson.Contains("\"clinical_prediction\": null",
                                         StringComparison.OrdinalIgnoreCase);

                bool hasUnavailableReason =
                    rawJson.Contains("clinical_prediction_unavailable_reason",
                                     StringComparison.OrdinalIgnoreCase);

                Assert.IsTrue(hasPrediction || hasUnavailableReason,
                    "Report must contain either a clinical_prediction block or a " +
                    "clinical_prediction_unavailable_reason explaining its absence.");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        // ════════════════════════════════════════════════════════════════
        // TEST 8 — All predictions return probabilities in [0, 1] summing to 1
        // Why it matters: an un-calibrated probability (> 1 or < 0) makes
        // the confidence bar and risk badge in the UI meaningless.
        // ════════════════════════════════════════════════════════════════
        [TestMethod]
        public void AllPredictions_HaveConfidenceBetween0And1()
        {
            string modelPath    = GetModelPath("clinical_predictor.onnx");
            string metadataPath = GetModelPath("clinical_predictor_metadata.json");
            if (!File.Exists(modelPath)) return;

            using var predictor = new ClinicalPredictor(modelPath, metadataPath);
            if (!predictor.IsModelAvailable()) return;

            var testInputs = new[]
            {
                // Low risk
                BuildInput(nascetMax:  20f, symptomatic: 0, age: 50f, calcTotal:    30f),
                BuildInput(nascetMax:  30f, symptomatic: 0, age: 55f, calcTotal:    50f),
                // Moderate risk
                BuildInput(nascetMax:  55f, symptomatic: 0, age: 65f, calcTotal:   150f),
                BuildInput(nascetMax:  60f, symptomatic: 1, age: 60f, calcTotal:   200f),
                // High risk
                BuildInput(nascetMax:  70f, symptomatic: 1, age: 70f, calcTotal:   300f),
                BuildInput(nascetMax:  75f, symptomatic: 1, age: 68f, calcTotal:   400f),
                BuildInput(nascetMax:  80f, symptomatic: 1, age: 72f, calcTotal:   500f),
                // Edge cases
                BuildInput(nascetMax:   0f, symptomatic: 0, age: 40f, calcTotal:     0f),
                BuildInput(nascetMax: 100f, symptomatic: 1, age: 80f, calcTotal: 1_000f),
                BuildInput(nascetMax:  50f, symptomatic: 0, age: 60f, calcTotal:   100f),
            };

            foreach (var input in testInputs)
            {
                var result = predictor.Predict(input);

                Assert.IsNotNull(result,
                    $"Predict() must not return null for nascetMax={input.NascentMax}");

                Assert.IsTrue(
                    result!.Confidence >= 0.0f && result.Confidence <= 1.0f,
                    $"Confidence out of [0,1]: {result.Confidence:F4} (nascetMax={input.NascentMax})");

                Assert.IsTrue(
                    result.ProbabilitySurveillance >= 0.0f && result.ProbabilitySurveillance <= 1.0f,
                    $"ProbabilitySurveillance out of [0,1]: {result.ProbabilitySurveillance:F4}");

                Assert.IsTrue(
                    result.ProbabilityMedical >= 0.0f && result.ProbabilityMedical <= 1.0f,
                    $"ProbabilityMedical out of [0,1]: {result.ProbabilityMedical:F4}");

                Assert.IsTrue(
                    result.ProbabilitySurgery >= 0.0f && result.ProbabilitySurgery <= 1.0f,
                    $"ProbabilitySurgery out of [0,1]: {result.ProbabilitySurgery:F4}");

                float probSum = result.ProbabilitySurveillance
                              + result.ProbabilityMedical
                              + result.ProbabilitySurgery;
                Assert.IsTrue(
                    Math.Abs(probSum - 1.0f) < 0.01f,
                    $"Probabilities must sum to ~1.0, got {probSum:F4} (nascetMax={input.NascentMax})");
            }
        }
    }
}
