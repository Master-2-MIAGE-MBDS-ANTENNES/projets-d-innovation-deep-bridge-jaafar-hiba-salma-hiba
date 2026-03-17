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
            for (int z = 0; z < zLen; z++)
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        var v = volume.VoxelData[z, y, x];
                        if (v < HU_MIN) v = HU_MIN;
                        else if (v > HU_MAX) v = HU_MAX;
                        clamped[z, y, x] = v;
                    }

            float[,,] filtered = useMedian3D ? MedianFilter3x3x3(clamped) : Gaussian3x3x3_Separable(clamped);

            var mask = new bool[zLen, yLen, xLen];
            for (int z = 0; z < zLen; z++)
                for (int y = 0; y < yLen; y++)
                    for (int x = 0; x < xLen; x++)
                    {
                        var val = filtered[z, y, x];
                        mask[z, y, x] = (val >= 150f && val <= 350f);
                    }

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
                var values = new List<float>(27);
                for (int y = 0; y < yLen; y++)
                {
                    for (int x = 0; x < xLen; x++)
                    {
                        values.Clear();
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
                                    values.Add(src[zz, yy, xx]);
                                }
                            }
                        }
                        values.Sort();
                        dst[z, y, x] = values[values.Count / 2];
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

            int[] k = { 1, 2, 1 };

            var tempX = new float[zLen, yLen, xLen];
            var tempXY = new float[zLen, yLen, xLen];
            var dst = new float[zLen, yLen, xLen];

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
                            int w = k[i + 1];
                            acc += src[z, y, xx] * w;
                            sumW += w;
                        }
                        tempX[z, y, x] = acc / Math.Max(1, sumW);
                    }
            });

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
                            int w = k[j + 1];
                            acc += tempX[z, yy, x] * w;
                            sumW += w;
                        }
                        tempXY[z, y, x] = acc / Math.Max(1, sumW);
                    }
            });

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
                            int w = k[kz + 1];
                            acc += tempXY[zz, y, x] * w;
                            sumW += w;
                        }
                        dst[z, y, x] = acc / Math.Max(1, sumW);
                    }
            });

            return dst;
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
    }
}
