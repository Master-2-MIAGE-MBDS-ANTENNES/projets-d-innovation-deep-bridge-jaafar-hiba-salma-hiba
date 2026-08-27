using System;
using System.Linq;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing.Quantification
{
    public class StenosisQuantificationService
    {
        /// <summary>
        /// Quantifies stenosis from a 3D mask and a DicomVolume (uses PixelSpacing).
        /// </summary>
        public StenosisResult3D Quantify(bool[,,] mask, DicomVolume volume)
        {
            double spacing = volume?.PixelSpacing ?? 1.0;
            return Analyze(mask, spacing);
        }

        /// <summary>
        /// Quantifies stenosis from a 3D mask and explicit spacing in mm.
        /// </summary>
        public StenosisResult3D Analyze(bool[,,] mask, double spacing)
        {
            var result = new StenosisResult3D();

            // 1. Calculate NASCET using existing class to avoid regression
            try
            {
                var extractor = new CenterlineExtractor();
                var centerlines = extractor.Extract(mask);

                if (centerlines != null && centerlines.Count > 0)
                {
                    var mainLine = centerlines.OrderByDescending(c => c.Nodes.Count).First();
                    var nascetCalc = new NascentCalculator();
                    var legacyResult = nascetCalc.Compute(mainLine, spacing);

                    result.NascetPercentage = legacyResult.StenosisPercent;
                    result.NascetStenosisDiameterMm = legacyResult.MinimumDiameterMm;
                    result.NascetReferenceDiameterMm = legacyResult.ReferenceDiameterMm;
                    result.NascetStatus = "Calculated (Existing Method)";
                }
                else
                {
                    result.NascetStatus = "No centerline found";
                }
            }
            catch (Exception ex)
            {
                result.NascetStatus = "NASCET Error: " + ex.Message;
            }

            // 2. Calculate ESCT using the new class
            try
            {
                var esctCalc = new EsctCalculator();
                var esctResult = esctCalc.Calculate(mask, spacing);

                result.EsctPercentage = esctResult.EsctPercentage;
                result.EsctStenosisDiameterMm = esctResult.EsctStenosisDiameterMm;
                result.EsctReferenceDiameterMm = esctResult.EsctReferenceDiameterMm;
                result.EsctStatus = esctResult.EsctStatus;
            }
            catch (Exception ex)
            {
                result.EsctStatus = "ESCT Error: " + ex.Message;
            }

            return result;
        }
    }
}
