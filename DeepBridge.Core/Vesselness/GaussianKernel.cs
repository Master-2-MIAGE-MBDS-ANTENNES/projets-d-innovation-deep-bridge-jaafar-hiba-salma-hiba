// DeepBridge.Core/Vesselness/GaussianKernel.cs
using System;
using System.Threading.Tasks;

namespace DeepBridge.Core.Vesselness
{
    public static class GaussianKernel
    {
        /// <summary>
        /// Applique un filtre Gaussien 3D séparable (3 passes 1D).
        /// Plus performant qu'un filtre 3D direct, résultat identique.
        /// </summary>
        /// <param name="volume">Volume d'entrée normalisé [0,1]</param>
        /// <param name="sigmaMm">Sigma en mm</param>
        /// <param name="spacingMm">Spacing [Z,Y,X] en mm</param>
        public static float[,,] Apply(float[,,] volume, double sigmaMm, double[] spacingMm)
        {
            int D = volume.GetLength(0);
            int H = volume.GetLength(1);
            int W = volume.GetLength(2);

            // Passe Z (axe 0)
            double sigmaZ = sigmaMm / spacingMm[0];
            float[] kernelZ = BuildKernel1D(sigmaZ);
            float[,,] tmp1 = Convolve1D(volume, kernelZ, axis: 0, D, H, W);

            // Passe Y (axe 1)
            double sigmaY = sigmaMm / spacingMm[1];
            float[] kernelY = BuildKernel1D(sigmaY);
            float[,,] tmp2 = Convolve1D(tmp1, kernelY, axis: 1, D, H, W);

            // Passe X (axe 2)
            double sigmaX = sigmaMm / spacingMm[2];
            float[] kernelX = BuildKernel1D(sigmaX);
            return Convolve1D(tmp2, kernelX, axis: 2, D, H, W);
        }

        // ── Noyau Gaussien 1D ──────────────────────────────────────

        /// <summary>Construit un noyau Gaussien 1D de largeur ±3σ.</summary>
        public static float[] BuildKernel1D(double sigma)
        {
            int half = (int)Math.Ceiling(3.0 * sigma);
            int size = 2 * half + 1;
            float[] k = new float[size];
            double sum = 0;

            for (int i = 0; i < size; i++)
            {
                double x = i - half;
                k[i] = (float)Math.Exp(-(x * x) / (2.0 * sigma * sigma));
                sum += k[i];
            }

            // Normaliser pour que la somme = 1
            for (int i = 0; i < size; i++) k[i] /= (float)sum;
            return k;
        }

        // ── Convolution 1D sur un axe ──────────────────────────────

        private static float[,,] Convolve1D(float[,,] src, float[] kernel,
                                             int axis, int D, int H, int W)
        {
            float[,,] dst = new float[D, H, W];
            int half = kernel.Length / 2;

            switch (axis)
            {
                case 0: // axe Z
                    Parallel.For(0, D, z => {
                        for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            float acc = 0f;
                            for (int k = 0; k < kernel.Length; k++)
                            {
                                int zz = Math.Clamp(z + k - half, 0, D - 1);
                                acc += src[zz, y, x] * kernel[k];
                            }
                            dst[z, y, x] = acc;
                        }
                    });
                    break;

                case 1: // axe Y
                    Parallel.For(0, D, z => {
                        for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            float acc = 0f;
                            for (int k = 0; k < kernel.Length; k++)
                            {
                                int yy = Math.Clamp(y + k - half, 0, H - 1);
                                acc += src[z, yy, x] * kernel[k];
                            }
                            dst[z, y, x] = acc;
                        }
                    });
                    break;

                case 2: // axe X
                    Parallel.For(0, D, z => {
                        for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                        {
                            float acc = 0f;
                            for (int k = 0; k < kernel.Length; k++)
                            {
                                int xx = Math.Clamp(x + k - half, 0, W - 1);
                                acc += src[z, y, xx] * kernel[k];
                            }
                            dst[z, y, x] = acc;
                        }
                    });
                    break;
            }
            return dst;
        }
    }
}
