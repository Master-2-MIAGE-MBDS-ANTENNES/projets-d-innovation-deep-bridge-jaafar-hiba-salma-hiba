using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.AI.Segmentation3D;
using DeepBridge.Core.Models;

namespace DeepBridge.Tests
{
    [TestClass]
    public class VolumePreprocessor3DTests
    {
        [TestMethod]
        public void Preprocess_NormalizesAndPadsCorrectly()
        {
            // Arrange
            var config = ModelConfiguration.Default();
            config.PatchSize = new[] { 10, 10, 10 };
            config.MinHU = 0;
            config.MaxHU = 1000;

            var volume = new DicomVolume
            {
                PatientID = "Test",
                PatientAge = "050Y",
                PatientSex = "M",
                StudyDate = "20240101",
                Modality = "CT",
                VoxelData = new float[8, 8, 8]
            };

            // Set some specific values
            volume.VoxelData[0, 0, 0] = 500f; // Expected: 0.5
            volume.VoxelData[1, 1, 1] = -100f; // Expected: 0.0 (clipped)
            volume.VoxelData[2, 2, 2] = 2000f; // Expected: 1.0 (clipped)

            var preprocessor = new VolumePreprocessor3D(config);

            // Act
            var processed = preprocessor.Preprocess(volume, out int padZ, out int padY, out int padX);

            // Assert
            Assert.AreEqual(2, padZ);
            Assert.AreEqual(2, padY);
            Assert.AreEqual(2, padX);
            Assert.AreEqual(10, processed.GetLength(0));
            Assert.AreEqual(10, processed.GetLength(1));
            Assert.AreEqual(10, processed.GetLength(2));

            Assert.AreEqual(0.5f, processed[0, 0, 0], 1e-5);
            Assert.AreEqual(0.0f, processed[1, 1, 1], 1e-5);
            Assert.AreEqual(1.0f, processed[2, 2, 2], 1e-5);
            
            // Check padded area
            Assert.AreEqual(0.0f, processed[9, 9, 9], 1e-5);
        }

        [TestMethod]
        public void UnpadMask_ReturnsOriginalDimensions()
        {
            // Arrange
            var config = ModelConfiguration.Default();
            var preprocessor = new VolumePreprocessor3D(config);
            bool[,,] paddedMask = new bool[10, 10, 10];
            paddedMask[1, 1, 1] = true;
            paddedMask[9, 9, 9] = true;

            // Act
            bool[,,] unpadded = preprocessor.UnpadMask(paddedMask, 8, 8, 8);

            // Assert
            Assert.AreEqual(8, unpadded.GetLength(0));
            Assert.AreEqual(8, unpadded.GetLength(1));
            Assert.AreEqual(8, unpadded.GetLength(2));
            Assert.IsTrue(unpadded[1, 1, 1]);
        }
    }
}
