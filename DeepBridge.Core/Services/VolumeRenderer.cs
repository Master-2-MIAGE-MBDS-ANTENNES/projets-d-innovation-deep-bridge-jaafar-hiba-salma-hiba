using DeepBridge.Core.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace DeepBridge.Core.Services
{
    /// <summary>
    /// Service pour générer un maillage 3D à partir d'un volume DICOM
    /// </summary>
    public class VolumeRenderer
    {
        /// <summary>
        /// Génère des points 3D à partir du volume DICOM pour la visualisation
        /// </summary>
        public List<(float X, float Y, float Z, float Intensity)> GenerateVolumePoints(DicomVolume volume, int samplingRate = 4)
        {
            var partitioner = Partitioner.Create(0, volume.Depth, Math.Max(1, volume.Depth / Environment.ProcessorCount));
            var localLists = new ConcurrentBag<List<(float, float, float, float)>>();

            float pixelSpacing = (float)volume.PixelSpacing;
            float sliceThickness = (float)volume.SliceThickness;

            Parallel.ForEach(partitioner, range =>
            {
                var localPoints = new List<(float, float, float, float)>();
                for (int z = range.Item1; z < range.Item2; z += samplingRate > 0 ? 1 : 1)
                {
                    if ((z - range.Item1) % samplingRate != 0 && z != range.Item1) continue;
                    // Align z to the sampling grid
                    int alignedZ = (z / samplingRate) * samplingRate;
                    if (alignedZ < range.Item1 || alignedZ >= range.Item2) continue;
                    if (alignedZ != z) continue;

                    for (int y = 0; y < volume.Height; y += samplingRate)
                    {
                        for (int x = 0; x < volume.Width; x += samplingRate)
                        {
                            float intensity = volume.VoxelData[z, y, x];
                            if (intensity > 100)
                            {
                                localPoints.Add((
                                    x * pixelSpacing,
                                    y * pixelSpacing,
                                    z * sliceThickness,
                                    intensity
                                ));
                            }
                        }
                    }
                }
                localLists.Add(localPoints);
            });

            var points = new List<(float, float, float, float)>();
            foreach (var list in localLists)
                points.AddRange(list);
            return points;
        }

        /// <summary>
        /// Calcule les statistiques du volume (min, max, moyenne)
        /// </summary>
        public (float Min, float Max, float Average) GetVolumeStats(DicomVolume volume)
        {
            int depth = volume.Depth;
            int height = volume.Height;
            int width = volume.Width;

            var localMins = new float[depth];
            var localMaxs = new float[depth];
            var localSums = new double[depth];

            for (int i = 0; i < depth; i++)
            {
                localMins[i] = float.MaxValue;
                localMaxs[i] = float.MinValue;
            }

            Parallel.For(0, depth, z =>
            {
                float lMin = float.MaxValue;
                float lMax = float.MinValue;
                double lSum = 0;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        float value = volume.VoxelData[z, y, x];
                        if (value < lMin) lMin = value;
                        if (value > lMax) lMax = value;
                        lSum += value;
                    }
                }

                localMins[z] = lMin;
                localMaxs[z] = lMax;
                localSums[z] = lSum;
            });

            float min = float.MaxValue;
            float max = float.MinValue;
            double sum = 0;
            for (int z = 0; z < depth; z++)
            {
                if (localMins[z] < min) min = localMins[z];
                if (localMaxs[z] > max) max = localMaxs[z];
                sum += localSums[z];
            }

            long count = (long)depth * height * width;
            return (min, max, (float)(sum / count));
        }
    }
}
