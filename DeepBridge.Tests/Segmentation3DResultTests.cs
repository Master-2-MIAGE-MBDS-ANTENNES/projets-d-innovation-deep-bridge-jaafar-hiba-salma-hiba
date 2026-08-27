using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.AI.Segmentation3D;

namespace DeepBridge.Tests
{
    [TestClass]
    public class Segmentation3DResultTests
    {
        [TestMethod]
        public void MaskAlias_ReturnsMask3D()
        {
            // Arrange
            var result = new Segmentation3DResult();
            bool[,,] mask = new bool[5, 5, 5];
            
            // Act
            result.Mask3D = mask;
            
            // Assert
            Assert.AreSame(mask, result.Mask);
        }
    }
}
