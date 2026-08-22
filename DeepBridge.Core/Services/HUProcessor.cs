using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DeepBridge.Core.Models;

namespace DeepBridge.Core.Services
{
    public class HUProcessor
    {
        private const float HU_MIN = -1024f;
        private const float HU_MAX = 3071f;

        public float MinHU { get; private set; }
        public float MaxHU { get; private set; }
        public float[,,] FilteredVolume { get; private set; }
        public bool[,,] VesselMask { get; private set; }

        public HUProcessor(DicomVolume volume, bool useMedian3D = true, float minHU = 150f, float maxHU = 350f)
        {
            if (volume == null) throw new ArgumentNullException(nameof(volume));
            if (volume.VoxelData == null) throw new ArgumentNullException(nameof(volume.VoxelData));

            MinHU = minHU;
            MaxHU = maxHU;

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
                        mask[z, y, x] = (val >= minHU && val <= maxHU);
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

                        // Fast in-place insertion sort on stack buffer (N <= 27)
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

            // Ping-pong between 2 buffers instead of allocating 3
            var bufA = new float[zLen, yLen, xLen];
            var bufB = new float[zLen, yLen, xLen];

            // Pass 1: X axis (src -> bufA)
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

            // Pass 2: Y axis (bufA -> bufB)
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

            // Pass 3: Z axis (bufB -> bufA)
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

        public float[,,] ApplyVascularWindowing(float[,,] volume = null)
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
