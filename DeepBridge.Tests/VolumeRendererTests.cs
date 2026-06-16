using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Core.Services;
using System.Linq;

namespace DeepBridge.Tests
{
    [TestClass]
    public class VolumeRendererTests
    {
        [TestMethod]
        public void GenerateVolumePoints_ValidVolume_ReturnsPointsOverThreshold()
        {
            // Arrangement : Volume 3D factice
            var vol = new DicomVolume 
            { 
                VoxelData = new float[10, 20, 30],
                PixelSpacing = 1.0,
                SliceThickness = 1.0
            };

            // Ajout de quelques points au-dessus du seuil (100) défini dans GenerateVolumePoints
            vol.VoxelData[1, 5, 5] = 150f;
            vol.VoxelData[5, 10, 15] = 200f;

            var renderer = new VolumeRenderer();

            // Act: Génération avec un sampling_rate de 1 pour être sûr de tomber sur nos points
            var points = renderer.GenerateVolumePoints(vol, samplingRate: 1);

            // Assert
            Assert.IsNotNull(points);
            Assert.IsTrue(points.Count >= 2, $"Devrait trouver au moins 2 points, trouvé {points.Count}");
            Assert.IsTrue(points.Any(p => p.Intensity == 150f), "Premier point non trouvé");
            Assert.IsTrue(points.Any(p => p.Intensity == 200f), "Second point non trouvé");
        }

        [TestMethod]
        public void GetVolumeStats_ValidVolume_ReturnsCorrectStats()
        {
            var vol = new DicomVolume 
            { 
                VoxelData = new float[2, 2, 2] // 8 voxels au total
            }; 

            vol.VoxelData[0, 0, 0] = -100f;
            vol.VoxelData[1, 1, 1] = 300f;
            // Tous les autres à 0, la somme est 200. Moyenne = 200 / 8 = 25.

            var renderer = new VolumeRenderer();

            // Act
            var stats = renderer.GetVolumeStats(vol);

            // Assert
            Assert.AreEqual(-100f, stats.Min);
            Assert.AreEqual(300f, stats.Max);
            Assert.AreEqual(25f, stats.Average);
        }
    }
}