// DeepBridge.Core/Vesselness/HessianComputer.cs
using System;
using System.Threading.Tasks;

namespace DeepBridge.Core.Vesselness
{
    /// <summary>
    /// Calcule les 6 composantes indépendantes de la matrice Hessienne,
    /// normalisées par σ² (normalisation scale-space de Lindeberg).
    /// Retourne un tableau de 6 volumes : [Hxx, Hyy, Hzz, Hxy, Hxz, Hyz]
    /// </summary>
    public static class HessianComputer
    {
        /// <summary>
        /// Indices des composantes dans le tableau retourné.
        /// </summary>
        public const int XX = 0, YY = 1, ZZ = 2, XY = 3, XZ = 4, YZ = 5;

        public static float[][,,] Compute(float[,,] smoothed,
                                           double sigmaMm,
                                           double[] spacingMm)
        {
            int D = smoothed.GetLength(0);
            int H = smoothed.GetLength(1);
            int W = smoothed.GetLength(2);

            // Allouer les 6 volumes de dérivées
            float[,,] hxx = new float[D, H, W];
            float[,,] hyy = new float[D, H, W];
            float[,,] hzz = new float[D, H, W];
            float[,,] hxy = new float[D, H, W];
            float[,,] hxz = new float[D, H, W];
            float[,,] hyz = new float[D, H, W];

            // Facteur de normalisation scale-space
            double sigma2 = sigmaMm * sigmaMm;

            // Espacements physiques pour les pas des différences finies
            double dz = spacingMm[0], dy = spacingMm[1], dx = spacingMm[2];

            Parallel.For(1, D - 1, z => {
                for (int y = 1; y < H - 1; y++)
                for (int x = 1; x < W - 1; x++)
                {
                    float c = smoothed[z, y, x];

                    // ── Dérivées secondes pures (axe unique) ──────
                    // ∂²I/∂x² ≈ (I[x+1] - 2I[x] + I[x-1]) / dx²
                    hxx[z,y,x] = (float)(sigma2 *
                        (smoothed[z,y,x+1] - 2*c + smoothed[z,y,x-1]) / (dx*dx));

                    hyy[z,y,x] = (float)(sigma2 *
                        (smoothed[z,y+1,x] - 2*c + smoothed[z,y-1,x]) / (dy*dy));

                    hzz[z,y,x] = (float)(sigma2 *
                        (smoothed[z+1,y,x] - 2*c + smoothed[z-1,y,x]) / (dz*dz));

                    // ── Dérivées secondes croisées ────────────────
                    // ∂²I/∂x∂y ≈ (I[x+1,y+1] - I[x-1,y+1] - I[x+1,y-1] + I[x-1,y-1]) / (4·dx·dy)
                    hxy[z,y,x] = (float)(sigma2 * (
                        smoothed[z,y+1,x+1] - smoothed[z,y+1,x-1]
                       -smoothed[z,y-1,x+1] + smoothed[z,y-1,x-1]
                    ) / (4.0 * dx * dy));

                    hxz[z,y,x] = (float)(sigma2 * (
                        smoothed[z+1,y,x+1] - smoothed[z+1,y,x-1]
                       -smoothed[z-1,y,x+1] + smoothed[z-1,y,x-1]
                    ) / (4.0 * dx * dz));

                    hyz[z,y,x] = (float)(sigma2 * (
                        smoothed[z+1,y+1,x] - smoothed[z+1,y-1,x]
                       -smoothed[z-1,y+1,x] + smoothed[z-1,y-1,x]
                    ) / (4.0 * dy * dz));
                }
            });

            return new float[][,,] { hxx, hyy, hzz, hxy, hxz, hyz };
        }
    }
}
