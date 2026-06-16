using System;
using System.Collections.Generic;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing
{
    public class StenosisResult
    {
        public string Side { get; set; } = string.Empty;
        public float StenosisPercent { get; set; }
        public float MinDiameterMm { get; set; }
        public float DistalDiameterMm { get; set; }
    }

    public class StenosisQuantifier
    {
        /// <summary>
        /// Quantifie la sténose carotidienne via la formule NASCET.
        /// </summary>
        public List<StenosisResult> Compute(bool[,,] vesselMask, float[,,] plaqueMask, DicomVolume volume)
        {
            int D = volume.Depth;
            int H = volume.Height;
            int W = volume.Width;
            float sz = (float)volume.SliceThickness;
            float sy = (float)volume.PixelSpacing;
            float sx = (float)volume.PixelSpacing;

            var results = new List<StenosisResult>
            {
                AnalyzeSide("Left", 0, W / 2, D, H, W, sz, sy, sx, vesselMask, plaqueMask),
                AnalyzeSide("Right", W / 2, W, D, H, W, sz, sy, sx, vesselMask, plaqueMask)
            };

            return results;
        }

        private StenosisResult AnalyzeSide(string side, int startX, int endX, int D, int H, int W,
                                           float sz, float sy, float sx,
                                           bool[,,] vesselMask, float[,,] plaqueMask)
        {
            float maxDistal = 0f;
            float minStenosis = float.MaxValue;
            bool vesselFound = false;

            for (int z = 0; z < D; z++)
            {
                long sumX = 0, sumY = 0;
                int countVessel = 0;
                int countPlaque = 0;

                for (int y = 0; y < H; y++)
                {
                    for (int x = startX; x < endX; x++)
                    {
                        if (vesselMask[z, y, x])
                        {
                            sumX += x;
                            sumY += y;
                            countVessel++;
                        }
                        if (plaqueMask[z, y, x] > 0.5f)
                        {
                            countPlaque++;
                        }
                    }
                }

                if (countVessel == 0 && countPlaque == 0) continue;

                vesselFound = true;
                float currentDiameter = 0f;

                if (countVessel > 0)
                {
                    int cx = (int)(sumX / countVessel);
                    int cy = (int)(sumY / countVessel);

                    float minRadiusToBg = float.MaxValue;

                    int searchRadiusX = (int)(15.0f / sx);
                    int searchRadiusY = (int)(15.0f / sy);

                    for (int dy = -searchRadiusY; dy <= searchRadiusY; dy++)
                    {
                        for (int dx = -searchRadiusX; dx <= searchRadiusX; dx++)
                        {
                            int ny = cy + dy;
                            int nx = cx + dx;

                            if (ny >= 0 && ny < H && nx >= startX && nx < endX)
                            {
                                if (!vesselMask[z, ny, nx])
                                {
                                    float dist = (float)Math.Sqrt((dy * sy) * (dy * sy) + (dx * sx) * (dx * sx));
                                    if (dist < minRadiusToBg) minRadiusToBg = dist;
                                }
                            }
                            else
                            {
                                float dist = (float)Math.Sqrt((dy * sy) * (dy * sy) + (dx * sx) * (dx * sx));
                                if (dist < minRadiusToBg) minRadiusToBg = dist;
                            }
                        }
                    }

                    if (minRadiusToBg == float.MaxValue) minRadiusToBg = 0f;
                    currentDiameter = minRadiusToBg * 2.0f;
                }
                else if (countPlaque > 0)
                {
                    currentDiameter = 0f; // Occlusion complète par plaque
                }

                if (currentDiameter > maxDistal) maxDistal = currentDiameter;
                
                // On ignore les diamètres nuls, car ils correspondent souvent 
                // à la fin de l'artère (base du crâne) plutôt qu'à une vraie occlusion.
                if (currentDiameter > 0.1f && currentDiameter < minStenosis) minStenosis = currentDiameter;
            }

            if (!vesselFound)
            {
                return new StenosisResult { Side = side, StenosisPercent = 0f, MinDiameterMm = 0f, DistalDiameterMm = 0f };
            }

            if (minStenosis == float.MaxValue) minStenosis = 0f;

            float stenosisPct = 0f;
            if (maxDistal > 0.001f)
            {
                stenosisPct = (1.0f - (minStenosis / maxDistal)) * 100.0f;
            }

            if (stenosisPct < 0f) stenosisPct = 0f;

            return new StenosisResult
            {
                Side = side,
                StenosisPercent = stenosisPct,
                MinDiameterMm = minStenosis,
                DistalDiameterMm = maxDistal
            };
        }
    }
}
