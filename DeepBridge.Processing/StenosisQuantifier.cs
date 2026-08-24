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
        public string Segment { get; set; } = "Internal"; // "Internal" (ICA) | "External" (ECA) | "Common" (CCA)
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
        /// Quantifie la sténose carotidienne via la formule NASCET et attribue un grade clinique
        /// en distinguant la Carotide Interne (ICA) et la Carotide Externe (ECA).
        /// </summary>
        public List<StenosisResult> Compute(bool[,,] vesselMask, float[,,] plaqueMask, DicomVolume volume)
        {
            // 1. Extraire les centerlines des carotides (ICA et ECA)
            var extractor = new CenterlineExtractor();
            var centerlines = extractor.Extract(vesselMask);

            // 2. Calculer le score NASCET pour chaque centerline
            var calculator = new NascentCalculator();
            var rawResults = new List<StenosisResult>();

            foreach (var cl in centerlines)
            {
                var result = calculator.Compute(cl, volume.PixelSpacing);
                result.Side = cl.Side;
                result.Segment = cl.Segment;
                result.Grade = GetGrade(result.StenosisPercent);
                rawResults.Add(result);
            }

            // 3. Calculer les biomarqueurs de plaque dans la paroi péri-vasculaire de chaque carotide
            ComputePlaqueMetrics(plaqueMask, volume, centerlines, rawResults);

            // 4. Structurer les résultats : Carotide Interne canonique (ICA) + Carotide Externe (ECA si présente)
            var finalResults = new List<StenosisResult>();

            // --- Côté Gauche ---
            var leftInternal = rawResults.FirstOrDefault(r => r.Side == "Left" && r.Segment == "Internal")
                               ?? rawResults.Where(r => r.Side == "Left").OrderByDescending(r => r.StenosisPercent).FirstOrDefault()
                               ?? new StenosisResult { Side = "Left", Segment = "Internal", StenosisPercent = 0, Grade = StenosisGrade.Normal };
            finalResults.Add(leftInternal);

            var leftExternals = rawResults.Where(r => r.Side == "Left" && r.Segment == "External").ToList();
            finalResults.AddRange(leftExternals);

            // --- Côté Droit ---
            var rightInternal = rawResults.FirstOrDefault(r => r.Side == "Right" && r.Segment == "Internal")
                                ?? rawResults.Where(r => r.Side == "Right").OrderByDescending(r => r.StenosisPercent).FirstOrDefault()
                                ?? new StenosisResult { Side = "Right", Segment = "Internal", StenosisPercent = 0, Grade = StenosisGrade.Normal };
            finalResults.Add(rightInternal);

            var rightExternals = rawResults.Where(r => r.Side == "Right" && r.Segment == "External").ToList();
            finalResults.AddRange(rightExternals);

            return finalResults;
        }

        private void ComputePlaqueMetrics(float[,,] plaqueMask, DicomVolume volume, List<VesselCenterline> centerlines, List<StenosisResult> results)
        {
            if (plaqueMask == null || volume?.VoxelData == null || centerlines == null || results == null) return;

            int D = plaqueMask.GetLength(0);
            int H = plaqueMask.GetLength(1);
            int W = plaqueMask.GetLength(2);

            double sliceThick = volume.SliceThickness > 0 ? volume.SliceThickness : 1.0;
            double pixelSpacing = volume.PixelSpacing > 0 ? volume.PixelSpacing : 1.0;
            double voxelVol = sliceThick * pixelSpacing * pixelSpacing;

            for (int i = 0; i < centerlines.Count && i < results.Count; i++)
            {
                var cl = centerlines[i];
                var r = results[i];
                if (cl.Nodes == null || cl.Nodes.Count == 0) continue;

                int calcCount = 0, softCount = 0, fibCount = 0;
                double sumHu = 0, maxHu = 0;
                var visited = new HashSet<(int z, int y, int x)>();

                foreach (var node in cl.Nodes)
                {
                    int z = node.Z;
                    if (z < 0 || z >= D) continue;

                    // Rayon équivalent de la lumière artérielle (lumen)
                    double rLumenPx = Math.Sqrt(Math.Max(1.0, node.AreaVoxels) / Math.PI);
                    // Zone péri-vasculaire restreinte à la paroi carotidienne (+ 2.5 mm autour de la lumière)
                    double wallThicknessPx = 2.5 / pixelSpacing;
                    double searchRadiusPx = rLumenPx + wallThicknessPx;
                    int radiusCeil = (int)Math.Ceiling(searchRadiusPx);

                    int minY = Math.Max(0, (int)Math.Floor(node.Y - radiusCeil));
                    int maxY = Math.Min(H - 1, (int)Math.Ceiling(node.Y + radiusCeil));
                    int minX = Math.Max(0, (int)Math.Floor(node.X - radiusCeil));
                    int maxX = Math.Min(W - 1, (int)Math.Ceiling(node.X + radiusCeil));

                    for (int y = minY; y <= maxY; y++)
                    {
                        for (int x = minX; x <= maxX; x++)
                        {
                            double dy = y - node.Y;
                            double dx = x - node.X;
                            if (dy * dy + dx * dx <= searchRadiusPx * searchRadiusPx)
                            {
                                if (visited.Add((z, y, x)))
                                {
                                    if (plaqueMask[z, y, x] > 0.5f)
                                    {
                                        float hu = volume.VoxelData[z, y, x];
                                        if (hu > maxHu) maxHu = hu;
                                        sumHu += hu;

                                        if (hu > 130f) calcCount++;
                                        else if (hu >= 50f) fibCount++;
                                        else if (hu > -50f) softCount++;
                                    }
                                }
                            }
                        }
                    }
                }

                int totalCount = calcCount + softCount + fibCount;
                r.CalcifiedVolumeMm3 = calcCount * voxelVol;
                r.SoftPlaqueVolumeMm3 = softCount * voxelVol;
                r.FibrousVolumeMm3 = fibCount * voxelVol;
                r.TotalPlaqueVolumeMm3 = totalCount * voxelVol;
                r.MeanPlaqueHu = totalCount > 0 ? (sumHu / totalCount) : 0;
                r.MaxPlaqueHu = maxHu;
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
