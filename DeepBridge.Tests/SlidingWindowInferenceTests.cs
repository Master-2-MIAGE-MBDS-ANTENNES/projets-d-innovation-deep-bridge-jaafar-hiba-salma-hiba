using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.AI.Segmentation3D;

namespace DeepBridge.Tests
{
    [TestClass]
    public class SlidingWindowInferenceTests
    {
        [TestMethod]
        public void TryLoadModel_WithMissingFile_ReturnsFalse()
        {
            // Arrange
            var config = ModelConfiguration.Default();
            config.ModelPath = "non_existent_model.onnx";
            var inference = new SlidingWindowInference(config);

            // Act
            bool loaded = inference.TryLoadModel();

            // Assert
            Assert.IsFalse(loaded);
        }

        [TestMethod]
        [ExpectedException(typeof(InvalidOperationException))]
        public void Infer_WithoutLoadingModel_ThrowsException()
        {
            // Arrange
            var config = ModelConfiguration.Default();
            var inference = new SlidingWindowInference(config);
            float[,,] volume = new float[10, 10, 10];

            // Act
            inference.Infer(volume);
        }
    }
}
