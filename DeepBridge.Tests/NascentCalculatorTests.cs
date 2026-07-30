using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Processing;

namespace DeepBridge.Tests
{
    [TestClass]
    public class NascentCalculatorTests
    {
        [TestMethod]
        public void NascentCalculator_ShouldComputeCorrectStenosis()
        {
            // Arrange
            var calculator = new NascentCalculator();
            var centerline = new VesselCenterline { Side = "Left" };
            
            // Simulating a vessel where the distal area is large (e.g. 100) and stenosis is small (e.g. 25)
            // Area = 100 -> D ~ 11.28
            // Area = 25 -> D ~ 5.64
            // Stenosis = (1 - 5.64/11.28) * 100 = 50%
            centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 100 });
            centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 100 });
            centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 25 }); // Stenosis point
            centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 100 });
            centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 100 });

            // Act
            var result = calculator.Compute(centerline, 1.0); // 1.0 mm spacing

            // Assert
            Assert.AreEqual("Left", result.Side);
            // Result should be around 50%
            // But wait, the calculator uses a moving average (window=3).
            // The moving average of (100, 25, 100) is 75. 
            // So the minimum diameter will be based on 75, not 25.
            // Let's create a wider stenosis so the moving average sees it.
            centerline.Nodes.Clear();
            for(int i=0; i<10; i++) centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 100 }); // Normal
            for(int i=0; i<3; i++) centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 25 });  // Stenosis
            for(int i=0; i<10; i++) centerline.Nodes.Add(new CenterlineNode { AreaVoxels = 100 }); // Normal
            
            result = calculator.Compute(centerline, 1.0);

            // D_distal (100 voxels area)
            // D = 2 * sqrt(100/pi) = 11.283
            // D_stenosis (25 voxels area)
            // D = 2 * sqrt(25/pi) = 5.641
            // Ratio = 0.5 -> 50% stenosis
            Assert.IsTrue(result.StenosisPercent > 45 && result.StenosisPercent < 55, $"Expected ~50%, got {result.StenosisPercent}%");
        }
    }
}
