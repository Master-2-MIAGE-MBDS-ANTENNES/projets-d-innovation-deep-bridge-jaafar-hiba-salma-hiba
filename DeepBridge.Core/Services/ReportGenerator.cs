using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using DeepBridge.Core.Models;

namespace DeepBridge.Core.Services
{
    public class PatientReport
    {
        public string PatientID { get; set; } = string.Empty;
        public DateTime GeneratedAt { get; set; }
        public bool UsedAIPipeline { get; set; }
        public double SliceThicknessMm { get; set; }
        public double PixelSpacingMm { get; set; }
        public List<object> StenosisFindings { get; set; } = new List<object>();
    }

    /// <summary>
    /// Generates a JSON report for the patient containing stenosis findings.
    /// </summary>
    public class ReportGenerator
    {
        public string GenerateAndSave(DicomVolume volume, bool usedAI, IEnumerable<object> stenosisResults, string outputDirectory)
        {
            var report = new PatientReport
            {
                PatientID = volume.PatientID ?? "Unknown",
                GeneratedAt = DateTime.Now,
                UsedAIPipeline = usedAI,
                SliceThicknessMm = volume.SliceThickness,
                PixelSpacingMm = volume.PixelSpacing,
                StenosisFindings = new List<object>(stenosisResults)
            };

            string json = JsonConvert.SerializeObject(report, Formatting.Indented);
            
            if (string.IsNullOrWhiteSpace(outputDirectory))
            {
                outputDirectory = AppDomain.CurrentDomain.BaseDirectory;
            }

            string safePatientId = string.IsNullOrWhiteSpace(report.PatientID) ? "Unknown" : report.PatientID;
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                safePatientId = safePatientId.Replace(c.ToString(), "_");
            }

            string fileName = $"Report_{safePatientId}_{DateTime.Now:yyyyMMdd_HHmmss}.json";
            string fullPath = Path.Combine(outputDirectory, fileName);

            File.WriteAllText(fullPath, json);

            return fullPath;
        }
    }
}
