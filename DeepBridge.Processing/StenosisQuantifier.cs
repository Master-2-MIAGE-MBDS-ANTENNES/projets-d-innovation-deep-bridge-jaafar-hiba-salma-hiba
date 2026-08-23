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

        // Caractérisation avancée de la plaque
        public double CalcifiedVolumeMm3 { get; set; }
        public double SoftPlaqueVolumeMm3 { get; set; }
        public double FibrousVolumeMm3 { get; set; }
        public double TotalPlaqueVolumeMm3 { get; set; }
        public double MeanPlaqueHu { get; set; }
        public double MaxPlaqueHu { get; set; }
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

            // 3. Calculer les biomarqueurs de plaque pour chaque côté (Gauche / Droite)
            ComputePlaqueMetrics(plaqueMask, volume, rawResults);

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

        private void ComputePlaqueMetrics(float[,,] plaqueMask, DicomVolume volume, List<StenosisResult> results)
        {
            if (plaqueMask == null || volume?.VoxelData == null) return;

            int D = plaqueMask.GetLength(0);
            int H = plaqueMask.GetLength(1);
            int W = plaqueMask.GetLength(2);

            double sliceThick = volume.SliceThickness > 0 ? volume.SliceThickness : 1.0;
            double pixelSpacing = volume.PixelSpacing > 0 ? volume.PixelSpacing : 1.0;
            double voxelVol = sliceThick * pixelSpacing * pixelSpacing;

            int leftCalc = 0, leftSoft = 0, leftFib = 0;
            double leftSumHu = 0, leftMaxHu = 0;

            int rightCalc = 0, rightSoft = 0, rightFib = 0;
            double rightSumHu = 0, rightMaxHu = 0;

            for (int z = 0; z < D; z++)
            {
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        if (plaqueMask[z, y, x] > 0.5f)
                        {
                            float hu = volume.VoxelData[z, y, x];
                            bool isLeft = x >= (W / 2.0); // convention radiologique

                            if (isLeft)
                            {
                                if (hu > leftMaxHu) leftMaxHu = hu;
                                leftSumHu += hu;
                                if (hu > 130f) leftCalc++;
                                else if (hu >= 50f) leftFib++;
                                else leftSoft++;
                            }
                            else
                            {
                                if (hu > rightMaxHu) rightMaxHu = hu;
                                rightSumHu += hu;
                                if (hu > 130f) rightCalc++;
                                else if (hu >= 50f) rightFib++;
                                else rightSoft++;
                            }
                        }
                    }
                }
            }

            foreach (var r in results)
            {
                if (r.Side == "Left")
                {
                    int total = leftCalc + leftSoft + leftFib;
                    r.CalcifiedVolumeMm3 = leftCalc * voxelVol;
                    r.SoftPlaqueVolumeMm3 = leftSoft * voxelVol;
                    r.FibrousVolumeMm3 = leftFib * voxelVol;
                    r.TotalPlaqueVolumeMm3 = total * voxelVol;
                    r.MeanPlaqueHu = total > 0 ? (leftSumHu / total) : 0;
                    r.MaxPlaqueHu = leftMaxHu;
                }
                else if (r.Side == "Right")
                {
                    int total = rightCalc + rightSoft + rightFib;
                    r.CalcifiedVolumeMm3 = rightCalc * voxelVol;
                    r.SoftPlaqueVolumeMm3 = rightSoft * voxelVol;
                    r.FibrousVolumeMm3 = rightFib * voxelVol;
                    r.TotalPlaqueVolumeMm3 = total * voxelVol;
                    r.MeanPlaqueHu = total > 0 ? (rightSumHu / total) : 0;
                    r.MaxPlaqueHu = rightMaxHu;
                }
            }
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
