using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Processing.Quantification;

namespace DeepBridge.Tests
{
    [TestClass]
    public class EsctCalculatorTests
    {
        [TestMethod]
        public void Calculate_NullMask_ReturnsNotCalculable()
        {
            // Arrange
            var calculator = new EsctCalculator();

            // Act
            var result = calculator.Calculate(null, 1.0);

            // Assert
            Assert.AreEqual("NOT_CALCULABLE", result.EsctStatus);
            Assert.AreEqual(0.0, result.EsctPercentage);
        }

        [TestMethod]
        public void Calculate_EmptyMask_ReturnsNotCalculable()
        {
            // Arrange
            var calculator = new EsctCalculator();
            bool[,,] emptyMask = new bool[10, 10, 10];

            // Act
            var result = calculator.Calculate(emptyMask, 1.0);

            // Assert
            Assert.AreEqual("NOT_CALCULABLE", result.EsctStatus);
        }
        
        [TestMethod]
        public void Calculate_ValidMask_ReturnsNotCalculableButProvidesLumenEstimates()
        {
            // Arrange
            var calculator = new EsctCalculator();
            bool[,,] mask = new bool[50, 50, 50];
            
            // Create a fake straight tube in the mask to simulate a vessel
            for (int z = 10; z < 40; z++)
            {
                for (int y = 20; y < 30; y++)
                {
                    for (int x = 20; x < 30; x++)
                    {
                        mask[z, y, x] = true;
                    }
                }
            }

            // Act
            var result = calculator.Calculate(mask, 1.0);

            // Assert
            Assert.AreEqual("NOT_CALCULABLE", result.EsctStatus);
            Assert.IsTrue(result.EsctReason.Contains("lumen"));
            
            // Should still compute some informational lumen diameters
            Assert.IsTrue(result.EsctLumenMinDiameterMm > 0);
            Assert.IsTrue(result.EsctLumenMaxDiameterMm > 0);
            
            // Percentage should remain strictly 0
            Assert.AreEqual(0.0, result.EsctPercentage);
        }
    }
}
