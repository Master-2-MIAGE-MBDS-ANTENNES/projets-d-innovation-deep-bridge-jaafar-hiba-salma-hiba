using DeepBridge.Core.Models;
using System;
using System.Collections.Generic;
using System.Linq;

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
            var points = new List<(float, float, float, float)>();

            // Échantillonnage du volume pour ne pas surcharger la visualisation
            for (int z = 0; z < volume.Depth; z += samplingRate)
            {
                for (int y = 0; y < volume.Height; y += samplingRate)
                {
                    for (int x = 0; x < volume.Width; x += samplingRate)
                    {
                        float intensity = volume.VoxelData[z, y, x];

                        // Filtrer pour afficher seulement les tissus denses (os, tissus)
                        // HU > 100 = tissus denses, os, etc.
                        if (intensity > 100)
                        {
                            points.Add((
                                x * (float)volume.PixelSpacing,
                                y * (float)volume.PixelSpacing,
                                z * (float)volume.SliceThickness,
                                intensity
                            ));
                        }
                    }
                }
            }

            return points;
        }

        /// <summary>
        /// Calcule les statistiques du volume (min, max, moyenne)
        /// </summary>
        public (float Min, float Max, float Average) GetVolumeStats(DicomVolume volume)
        {
            float min = float.MaxValue;
            float max = float.MinValue;
            double sum = 0;
            long count = 0;

            for (int z = 0; z < volume.Depth; z++)
            {
                for (int y = 0; y < volume.Height; y++)
                {
                    for (int x = 0; x < volume.Width; x++)
                    {
                        float value = volume.VoxelData[z, y, x];
                        if (value < min) min = value;
                        if (value > max) max = value;
                        sum += value;
                        count++;
                    }
                }
            }

            return (min, max, (float)(sum / count));
        }
    }
}
