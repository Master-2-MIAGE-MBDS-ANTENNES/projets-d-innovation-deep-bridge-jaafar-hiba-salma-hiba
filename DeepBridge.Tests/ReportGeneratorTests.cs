using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Core.Services;
using DeepBridge.Processing;

namespace DeepBridge.Tests
{
    [TestClass]
    public class ReportGeneratorTests
    {
        [TestMethod]
        public void ReportGenerator_ShouldCreateValidJsonFile()
        {
            // Arrange
            var volume = new DicomVolume
            {
                PatientID = "TEST_PATIENT",
                SourceFileName = "original_study_folder",
                SliceThickness = 1.0,
                PixelSpacing = 0.5
            };

            var results = new List<object>
            {
                new StenosisResult { Side = "Left", StenosisPercent = 55.0, Grade = StenosisGrade.Mild },
                new StenosisResult { Side = "Right", StenosisPercent = 85.0, Grade = StenosisGrade.Severe }
            };

            var generator = new ReportGenerator();
            string tempDir = Path.GetTempPath();

            // Act
            string reportPath = generator.GenerateAndSave(volume, true, results, tempDir);

            // Assert
            Assert.IsTrue(File.Exists(reportPath));
            string json = File.ReadAllText(reportPath);
            Assert.IsTrue(json.Contains("TEST_PATIENT"));
            Assert.IsTrue(json.Contains("UsedAIPipeline"));
            Assert.IsTrue(json.Contains("StenosisFindings"));
            Assert.IsTrue(json.Contains("Severe"));
            Assert.IsTrue(json.Contains("original_study_folder"));
            Assert.IsTrue(json.Contains("generated_report_file"));

            // Cleanup
            if (File.Exists(reportPath))
            {
                File.Delete(reportPath);
            }
        }
    }
}
