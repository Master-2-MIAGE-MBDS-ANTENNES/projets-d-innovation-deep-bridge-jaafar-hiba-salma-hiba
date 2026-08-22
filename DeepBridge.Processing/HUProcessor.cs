using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing
{
    /// <summary>
    /// HUProcessor : traite un volume 3D déjà converti en HU (float[Z,Y,X])
    /// - clamp HU dans [-1024,3071]
    /// - filtrage (médian 3D par défaut ou gaussien séparable)
    /// - extraction d'un masque vaisseaux (150..350 HU)
    /// - application d'un vascular windowing (clip -100..500 puis normalisation [0,1])
    /// - 3 méthodes de réduction de bruit comparables : Gaussien, Médian 3D, Diffusion Anisotropique
    /// </summary>
    public class HUProcessor
    {
        private const float HU_MIN = -1024f;
        private const float HU_MAX = 3071f;

        public float[,,] FilteredVolume { get; private set; }
        public bool[,,] VesselMask { get; private set; }

        public HUProcessor(DicomVolume volume, bool useMedian3D = true)
        {
            if (volume == null) throw new ArgumentNullException(nameof(volume));
            if (volume.VoxelData == null) throw new ArgumentNullException(nameof(volume.VoxelData));

            int zLen = volume.Depth;
            int yLen = volume.Height;
            int xLen = volume.Width;

            var clamped = new float[zLen, yLen, xLen];
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        var v = volume.VoxelData[z, y, x];
                        if (v < HU_MIN) v = HU_MIN;
                        else if (v > HU_MAX) v = HU_MAX;
                        clamped[z, y, x] = v;
                    }
            });

            float[,,] filtered = useMedian3D ? MedianFilter3x3x3(clamped) : Gaussian3x3x3_Separable(clamped);

            var mask = new bool[zLen, yLen, xLen];
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        var val = filtered[z, y, x];
                        mask[z, y, x] = (val >= 150f && val <= 350f);
                    }
            });

            FilteredVolume = filtered;
            VesselMask = mask;
        }

        private static float[,,] MedianFilter3x3x3(float[,,] src)
        {
            int zLen = src.GetLength(0);
            int yLen = src.GetLength(1);
            int xLen = src.GetLength(2);
            var dst = new float[zLen, yLen, xLen];

            Parallel.For(0, zLen, z =>
            {
                Span<float> buf = stackalloc float[27];
                for (int y = 0; y < yLen; y++)
                {
                    for (int x = 0; x < xLen; x++)
                    {
                        int count = 0;
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            int zz = z + dz;
                            if (zz < 0 || zz >= zLen) continue;
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                int yy = y + dy;
                                if (yy < 0 || yy >= yLen) continue;
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    int xx = x + dx;
                                    if (xx < 0 || xx >= xLen) continue;
                                    buf[count++] = src[zz, yy, xx];
                                }
                            }
                        }

                        // Fast stack insertion sort
                        for (int i = 1; i < count; i++)
                        {
                            float key = buf[i];
                            int j = i - 1;
                            while (j >= 0 && buf[j] > key)
                            {
                                buf[j + 1] = buf[j];
                                j--;
                            }
                            buf[j + 1] = key;
                        }

                        dst[z, y, x] = buf[count / 2];
                    }
                }
            });

            return dst;
        }

        private static float[,,] Gaussian3x3x3_Separable(float[,,] src)
        {
            int zLen = src.GetLength(0);
            int yLen = src.GetLength(1);
            int xLen = src.GetLength(2);

            var bufA = new float[zLen, yLen, xLen];
            var bufB = new float[zLen, yLen, xLen];

            // Pass 1: X axis
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        int sumW = 0;
                        float acc = 0f;
                        for (int i = -1; i <= 1; i++)
                        {
                            int xx = x + i;
                            if (xx < 0 || xx >= xLen) continue;
                            int w = (i == 0) ? 2 : 1;
                            acc += src[z, y, xx] * w;
                            sumW += w;
                        }
                        bufA[z, y, x] = acc / Math.Max(1, sumW);
                    }
            });

            // Pass 2: Y axis
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        int sumW = 0;
                        float acc = 0f;
                        for (int j = -1; j <= 1; j++)
                        {
                            int yy = y + j;
                            if (yy < 0 || yy >= yLen) continue;
                            int w = (j == 0) ? 2 : 1;
                            acc += bufA[z, yy, x] * w;
                            sumW += w;
                        }
                        bufB[z, y, x] = acc / Math.Max(1, sumW);
                    }
            });

            // Pass 3: Z axis
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        int sumW = 0;
                        float acc = 0f;
                        for (int kz = -1; kz <= 1; kz++)
                        {
                            int zz = z + kz;
                            if (zz < 0 || zz >= zLen) continue;
                            int w = (kz == 0) ? 2 : 1;
                            acc += bufB[zz, y, x] * w;
                            sumW += w;
                        }
                        bufA[z, y, x] = acc / Math.Max(1, sumW);
                    }
            });

            return bufA;
        }

        /// <summary>
        /// Clip entre -100 et +500 puis normalise dans [0,1].
        /// Si volume est null, utilise FilteredVolume.
        /// </summary>
        public float[,,] ApplyVascularWindowing(float[,,]? volume = null)
        {
            var src = volume ?? FilteredVolume;
            if (src == null) throw new ArgumentNullException(nameof(volume), "Aucun volume disponible.");

            int zLen = src.GetLength(0);
            int yLen = src.GetLength(1);
            int xLen = src.GetLength(2);

            const float winLow = -100f;
            const float winHigh = 500f;
            float range = winHigh - winLow;

            var dst = new float[zLen, yLen, xLen];
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        float v = src[z, y, x];
                        if (v < winLow) v = winLow;
                        else if (v > winHigh) v = winHigh;
                        dst[z, y, x] = (v - winLow) / range;
                    }
            });

            return dst;
        }

        // ─────────────────────────────────────────────────────────────────────
        // TÂCHE 2.3 — 3 méthodes de réduction de bruit 
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Filtre Gaussien 3D séparable avec sigma configurable.
        /// Rapide, bon point de départ pour réduire le bruit général.
        /// </summary>
        /// <param name="volume">Volume normalisé float[Z,Y,X]</param>
        /// <param name="sigma">Écart-type du noyau gaussien (défaut 0.8)</param>
        public static float[,,] ApplyGaussianFilter(float[,,] volume, float sigma = 0.8f)
        {
            if (volume == null) throw new ArgumentNullException(nameof(volume));

            int zLen = volume.GetLength(0);
            int yLen = volume.GetLength(1);
            int xLen = volume.GetLength(2);

            // Calcul du noyau 1D gaussien (rayon = 3*sigma arrondi)
            int radius = Math.Max(1, (int)Math.Ceiling(3 * sigma));
            int size = 2 * radius + 1;
            float[] kernel = new float[size];
            float sum = 0f;
            for (int i = 0; i < size; i++)
            {
                float x = i - radius;
                kernel[i] = (float)Math.Exp(-(x * x) / (2 * sigma * sigma));
                sum += kernel[i];
            }
            for (int i = 0; i < size; i++) kernel[i] /= sum;

            // Convolution séparable : X → Y → Z
            var tempX = new float[zLen, yLen, xLen];
            var tempXY = new float[zLen, yLen, xLen];
            var dst = new float[zLen, yLen, xLen];

            // Passe X
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        float acc = 0f, w = 0f;
                        for (int i = -radius; i <= radius; i++)
                        {
                            int xx = x + i;
                            if (xx < 0 || xx >= xLen) continue;
                            float kw = kernel[i + radius];
                            acc += volume[z, y, xx] * kw;
                            w += kw;
                        }
                        tempX[z, y, x] = acc / Math.Max(1e-6f, w);
                    }
            });

            // Passe Y
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        float acc = 0f, w = 0f;
                        for (int j = -radius; j <= radius; j++)
                        {
                            int yy = y + j;
                            if (yy < 0 || yy >= yLen) continue;
                            float kw = kernel[j + radius];
                            acc += tempX[z, yy, x] * kw;
                            w += kw;
                        }
                        tempXY[z, y, x] = acc / Math.Max(1e-6f, w);
                    }
            });

            // Passe Z
            Parallel.For(0, zLen, z =>
            {
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        float acc = 0f, w = 0f;
                        for (int kz = -radius; kz <= radius; kz++)
                        {
                            int zz = z + kz;
                            if (zz < 0 || zz >= zLen) continue;
                            float kw = kernel[kz + radius];
                            acc += tempXY[zz, y, x] * kw;
                            w += kw;
                        }
                        dst[z, y, x] = acc / Math.Max(1e-6f, w);
                    }
            });

            return dst;
        }

        /// <summary>
        /// Filtre Médian 3D avec noyau configurable.
        /// Meilleur pour éliminer les artefacts ponctuels (sel et poivre).
        /// </summary>
        /// <param name="volume">Volume normalisé float[Z,Y,X]</param>
        /// <param name="kernelSize">Taille du noyau (défaut 3 → noyau 3x3x3)</param>
        public static float[,,] ApplyMedianFilter3D(float[,,] volume, int kernelSize = 3)
        {
            if (volume == null) throw new ArgumentNullException(nameof(volume));
            if (kernelSize % 2 == 0) kernelSize++;  // force impair

            int zLen = volume.GetLength(0);
            int yLen = volume.GetLength(1);
            int xLen = volume.GetLength(2);
            int r = kernelSize / 2;
            int maxCap = kernelSize * kernelSize * kernelSize;
            var dst = new float[zLen, yLen, xLen];

            Parallel.For(0, zLen, z =>
            {
                Span<float> buf = (maxCap <= 125) ? stackalloc float[maxCap] : new float[maxCap];
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        int count = 0;
                        for (int dz = -r; dz <= r; dz++)
                        {
                            int zz = z + dz;
                            if (zz < 0 || zz >= zLen) continue;
                            for (int dy = -r; dy <= r; dy++)
                            {
                                int yy = y + dy;
                                if (yy < 0 || yy >= yLen) continue;
                                for (int dx = -r; dx <= r; dx++)
                                {
                                    int xx = x + dx;
                                    if (xx < 0 || xx >= xLen) continue;
                                    buf[count++] = volume[zz, yy, xx];
                                }
                            }
                        }

                        // Fast insertion sort
                        for (int i = 1; i < count; i++)
                        {
                            float key = buf[i];
                            int j = i - 1;
                            while (j >= 0 && buf[j] > key)
                            {
                                buf[j + 1] = buf[j];
                                j--;
                            }
                            buf[j + 1] = key;
                        }

                        dst[z, y, x] = buf[count / 2];
                    }
            });

            return dst;
        }

        /// <summary>
        /// Diffusion Anisotropique (Perona-Malik).
        /// Préserve les bords vasculaires tout en lissant l'intérieur des tissus.
        /// Meilleur résultat mais plus lent.
        /// </summary>
        /// <param name="volume">Volume normalisé float[Z,Y,X]</param>
        /// <param name="iterations">Nombre d'itérations (défaut 10)</param>
        /// <param name="kappa">Sensibilité aux bords — valeur basse = bords très préservés (défaut 30)</param>
        public static float[,,] ApplyAnisotropicDiffusion(float[,,] volume, int iterations = 10, float kappa = 30f)
        {
            if (volume == null) throw new ArgumentNullException(nameof(volume));

            int zLen = volume.GetLength(0);
            int yLen = volume.GetLength(1);
            int xLen = volume.GetLength(2);

            const float lambda = 0.1f; // pas de diffusion (stabilité < 1/6 en 3D)

            // Copie du volume de départ
            var current = new float[zLen, yLen, xLen];
            Array.Copy(volume, current, volume.Length);

            var next = new float[zLen, yLen, xLen];

            for (int iter = 0; iter < iterations; iter++)
            {
                Parallel.For(1, zLen - 1, z =>
                {
                    for (int y = 1; y < yLen - 1; y++)
                        for (int x = 1; x < xLen - 1; x++)
                        {
                            float c = current[z, y, x];

                            // Gradients dans les 6 directions
                            float dN = current[z, y - 1, x] - c;
                            float dS = current[z, y + 1, x] - c;
                            float dE = current[z, y, x + 1] - c;
                            float dW = current[z, y, x - 1] - c;
                            float dU = current[z - 1, y, x] - c;
                            float dD = current[z + 1, y, x] - c;

                            // Fonction de diffusion Perona-Malik : c(x) = exp(-(x/kappa)^2)
                            float cN = (float)Math.Exp(-((dN / kappa) * (dN / kappa)));
                            float cS = (float)Math.Exp(-((dS / kappa) * (dS / kappa)));
                            float cE = (float)Math.Exp(-((dE / kappa) * (dE / kappa)));
                            float cW = (float)Math.Exp(-((dW / kappa) * (dW / kappa)));
                            float cU = (float)Math.Exp(-((dU / kappa) * (dU / kappa)));
                            float cD = (float)Math.Exp(-((dD / kappa) * (dD / kappa)));

                            next[z, y, x] = c + lambda * (cN * dN + cS * dS + cE * dE + cW * dW + cU * dU + cD * dD);
                        }
                });

                // Copie next → current pour l'itération suivante
                Array.Copy(next, current, next.Length);
            }

            return current;
        }
    }
}