using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.AI;

namespace DeepBridge.Tests
{
    [TestClass]
    public class InferenceEngineTests
    {
        [TestMethod]
        public void InferenceEngine_WithMissingModel_ShouldFallbackSafely()
        {
            // Arrange
            string dummyPath = "non_existent_model.onnx";
            using var engine = new InferenceEngine(dummyPath);
            
            // Act
            bool isLoaded = engine.IsModelLoaded();
            var result = engine.Predict(new float[10, 10, 10]);

            // Assert
            Assert.IsFalse(isLoaded);
            Assert.IsNull(result, "Predict should return null if the model is not loaded to allow Frangi fallback.");
        }
    }
}
