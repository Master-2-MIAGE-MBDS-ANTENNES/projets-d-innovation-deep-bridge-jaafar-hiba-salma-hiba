using System;
using System.Collections.Generic;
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
            // 1. Extraire les centerlines des deux carotides
            var extractor = new CenterlineExtractor();
            var centerlines = extractor.Extract(vesselMask);

            // 2. Calculer le score NASCET pour chaque centerline
            var calculator = new NascentCalculator();
            var results = new List<StenosisResult>();

            foreach (var cl in centerlines)
            {
                var result = calculator.Compute(cl, volume.PixelSpacing);
                result.Grade = GetGrade(result.StenosisPercent);
                results.Add(result);
            }

            // Assurer qu'on a bien Left et Right même s'ils n'ont pas été détectés
            if (!results.Exists(r => r.Side == "Left"))
                results.Add(new StenosisResult { Side = "Left", StenosisPercent = 0, Grade = StenosisGrade.Normal });
            
            if (!results.Exists(r => r.Side == "Right"))
                results.Add(new StenosisResult { Side = "Right", StenosisPercent = 0, Grade = StenosisGrade.Normal });

            return results;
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
