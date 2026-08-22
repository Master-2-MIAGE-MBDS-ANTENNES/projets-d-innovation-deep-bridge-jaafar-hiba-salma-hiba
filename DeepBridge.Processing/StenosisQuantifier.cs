using System;
using System.Collections.Generic;
using System.Linq;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing
{
    [Newtonsoft.Json.JsonConverter(typeof(Newtonsoft.Json.Converters.StringEnumConverter))]
    public enum StenosisGrade
    {
        Normal,     // < 50%
        Mild,       // 50-69%
        Moderate,   // 70-79%
        Severe,     // 80-99%
        Occlusion   // 100%
    }

    public class StenosisResult
    {
        public string Side { get; set; } = string.Empty;
        public double StenosisPercent { get; set; }
        public double MinimumDiameterMm { get; set; }
        public double ReferenceDiameterMm { get; set; }
        public StenosisGrade Grade { get; set; }
    }

    public class StenosisQuantifier
    {
        /// <summary>
        /// Quantifie la sténose carotidienne via la formule NASCET et attribue un grade clinique.
        /// </summary>
        public List<StenosisResult> Compute(bool[,,] vesselMask, float[,,] plaqueMask, DicomVolume volume)
        {
            // 1. Extraire les centerlines des carotides
            var extractor = new CenterlineExtractor();
            var centerlines = extractor.Extract(vesselMask);

            // 2. Calculer le score NASCET pour chaque centerline
            var calculator = new NascentCalculator();
            var rawResults = new List<StenosisResult>();

            foreach (var cl in centerlines)
            {
                var result = calculator.Compute(cl, volume.PixelSpacing);
                result.Grade = GetGrade(result.StenosisPercent);
                rawResults.Add(result);
            }

            // Exactly one Left and one Right (clinically canonical)
            var finalResults = new List<StenosisResult>();

            var left = rawResults.Where(r => r.Side == "Left").OrderByDescending(r => r.StenosisPercent).FirstOrDefault()
                       ?? new StenosisResult { Side = "Left", StenosisPercent = 0, Grade = StenosisGrade.Normal };

            var right = rawResults.Where(r => r.Side == "Right").OrderByDescending(r => r.StenosisPercent).FirstOrDefault()
                        ?? new StenosisResult { Side = "Right", StenosisPercent = 0, Grade = StenosisGrade.Normal };

            finalResults.Add(left);
            finalResults.Add(right);

            return finalResults;
        }

        private StenosisGrade GetGrade(double stenosisPercent)
        {
            if (stenosisPercent >= 100) return StenosisGrade.Occlusion;
            if (stenosisPercent >= 80) return StenosisGrade.Severe;
            if (stenosisPercent >= 70) return StenosisGrade.Moderate;
            if (stenosisPercent >= 50) return StenosisGrade.Mild;
            return StenosisGrade.Normal;
        }
    }
}
