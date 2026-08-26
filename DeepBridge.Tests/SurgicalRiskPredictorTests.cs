using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.AI;
using DeepBridge.Core.Models;
using DeepBridge.Core.Services;

namespace DeepBridge.Tests
{
    [TestClass]
    public class SurgicalRiskPredictorTests
    {
        [TestMethod]
        public void Predictor_ShouldInitialize_WithoutCrashing()
        {
            using var predictor = new SurgicalRiskPredictor();
            Assert.IsNotNull(predictor);
        }

        [TestMethod]
        public void Predictor_Objective2a_FavorableRisk_ShouldRecommendSurgery()
        {
            // Patient 60yo M, Asymptomatic, mild HTA, severe stenosis 85%
            using var predictor = new SurgicalRiskPredictor();
            var input = new SurgicalRiskInput
            {
                Age = 60,
                SexEncoded = 1,
                Symptomatic = 0,
                Hypertension = 1,
                StenosisMax = 85,
                RiskScore = 55
            };

            var assessment = predictor.Predict(input);

            Assert.IsNotNull(assessment);
            Assert.AreEqual("surgery_recommended", assessment.Indication);
            Assert.IsTrue(assessment.SuccessRateWithoutComplicationPercent >= 85.0, $"Expected >= 85%, got {assessment.SuccessRateWithoutComplicationPercent}%");
            Assert.IsTrue(assessment.ComplicationRiskJ30Percent <= 15.0, $"Expected <= 15%, got {assessment.ComplicationRiskJ30Percent}%");
            Assert.IsFalse(assessment.IsHighRisk);
            Assert.IsTrue(assessment.RecommendationSummary.Contains("2.a") || assessment.RecommendationSummary.Contains("opéré"));
        }

        [TestMethod]
        public void Predictor_Objective2b_ExcessComplicationRisk_ShouldWarnContraindication()
        {
            // Patient 86yo F, Symptomatic (recent stroke/TIA), HTA, severe stenosis 90%
            using var predictor = new SurgicalRiskPredictor();
            var input = new SurgicalRiskInput
            {
                Age = 86,
                SexEncoded = 0,
                Symptomatic = 1,
                Hypertension = 1,
                StenosisMax = 90,
                RiskScore = 110
            };

            var assessment = predictor.Predict(input);

            Assert.IsNotNull(assessment);
            Assert.IsTrue(assessment.ComplicationRiskJ30Percent >= 18.0, $"Expected >= 18%, got {assessment.ComplicationRiskJ30Percent}%");
            Assert.IsTrue(assessment.IsHighRisk);
            Assert.AreEqual("medical_preferred_high_surgical_risk", assessment.Indication);
            Assert.IsTrue(assessment.RecommendationSummary.Contains("2.b") || assessment.RecommendationSummary.Contains("important"));
        }

        [TestMethod]
        public void Predictor_MildStenosis_ShouldRecommendSurveillance()
        {
            using var predictor = new SurgicalRiskPredictor();
            var input = new SurgicalRiskInput
            {
                Age = 65,
                SexEncoded = 1,
                Symptomatic = 0,
                Hypertension = 0,
                StenosisMax = 35,
                RiskScore = 30
            };

            var assessment = predictor.Predict(input);

            Assert.IsNotNull(assessment);
            Assert.AreEqual("surveillance", assessment.Indication);
        }

        [TestMethod]
        public void ReportGenerator_ShouldInclude_SurgicalRiskAssessment()
        {
            var volume = new DicomVolume
            {
                PatientID = "TEST_SURG_RISK",
                PatientAge = "70",
                PatientSex = "M",
                SliceThickness = 0.625,
                PixelSpacing = 0.5,
                VoxelData = new float[10, 10, 10]
            };

            var stenosisResults = new List<object>
            {
                new { Side = "Left", Segment = "Internal", StenosisPercent = 85.0 }
            };

            string tempDir = Path.Combine(Path.GetTempPath(), "DeepBridgeTests_" + Guid.NewGuid());
            Directory.CreateDirectory(tempDir);

            try
            {
                var generator = new ReportGenerator();
                string path = generator.GenerateAndSave(volume, false, stenosisResults, tempDir);

                Assert.IsTrue(File.Exists(path));
                string json = File.ReadAllText(path);

                Assert.IsTrue(json.Contains("surgical_risk_assessment"));
                Assert.IsTrue(json.Contains("success_rate_without_complication_percent"));
                Assert.IsTrue(json.Contains("complication_risk_j30_percent"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }
    }
}
