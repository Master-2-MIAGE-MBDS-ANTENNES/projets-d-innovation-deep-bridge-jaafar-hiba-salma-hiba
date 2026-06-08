using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Processing;

namespace DeepBridge.Tests
{
    [TestClass]
    public class PlaqueDetectorTests
    {
        [TestMethod]
        public void Plaque_HU400Sphere_Detected()
        {
            var vol = new DicomVolume { VoxelData = new float[16, 16, 16] };
            for (int z=0; z<16; z++) for(int y=0; y<16; y++) for(int x=0; x<16; x++)
            {
                vol.VoxelData[z,y,x] = -500f;
            }

            int countTrue = 0;
            // Sphere radius 5
            for (int z=0; z<16; z++) for(int y=0; y<16; y++) for(int x=0; x<16; x++)
            {
                double dist = System.Math.Sqrt((z-8)*(z-8) + (y-8)*(y-8) + (x-8)*(x-8));
                if (dist <= 5)
                {
                    vol.VoxelData[z,y,x] = 400f;
                    countTrue++;
                }
            }

            var detector = new PlaqueDetector();
            float[,,] mask = detector.Detect(vol);

            int countDetected = 0;
            for (int z=0; z<16; z++) for(int y=0; y<16; y++) for(int x=0; x<16; x++)
                if (mask[z,y,x] > 0.5f) countDetected++;

            double error = System.Math.Abs(countDetected - countTrue) / (double)countTrue;
            Assert.IsTrue(error < 0.2, $"Volume detecte eloigne du volume vrai: error={error}");
        }

        [TestMethod]
        public void Plaque_HU129_NotDetected()
        {
            var vol = new DicomVolume { VoxelData = new float[8, 8, 8] };
            vol.VoxelData[4,4,4] = 129f; // boundary

            var detector = new PlaqueDetector();
            float[,,] mask = detector.Detect(vol);

            Assert.AreEqual(0f, mask[4,4,4], 0.001f);
        }

        [TestMethod]
        public void Plaque_HU801_NotDetected()
        {
            var vol = new DicomVolume { VoxelData = new float[8, 8, 8] };
            vol.VoxelData[4,4,4] = 801f;

            var detector = new PlaqueDetector();
            float[,,] mask = detector.Detect(vol);

            Assert.AreEqual(0f, mask[4,4,4], 0.001f);
        }

        [TestMethod]
        public void Plaque_MorphologicalClosing_FillsGaps()
        {
            var vol = new DicomVolume { VoxelData = new float[8, 8, 8] };
            // Un bloc 3x3x3 avec un trou au milieu
            for (int z=2; z<=4; z++) for(int y=2; y<=4; y++) for(int x=2; x<=4; x++)
                vol.VoxelData[z,y,x] = 400f;
            
            vol.VoxelData[3,3,3] = -500f; // Gap !

            var detector = new PlaqueDetector();
            float[,,] mask = detector.Detect(vol);

            Assert.AreEqual(1f, mask[3,3,3], 0.001f, "Gap non rempli par la fermeture.");
        }
    }
}
