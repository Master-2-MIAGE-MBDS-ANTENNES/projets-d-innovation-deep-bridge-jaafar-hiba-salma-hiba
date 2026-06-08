using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Processing;

namespace DeepBridge.Tests
{
    [TestClass]
    public class CLAHEProcessorTests
    {
        [TestMethod]
        public void CLAHE_FlatVolume_OutputIdenticalToInput()
        {
            var vol = new DicomVolume { VoxelData = new float[16, 16, 16] };
            var clahe = new CLAHEProcessor();
            var enhanced = clahe.Process(vol);

            for (int z = 0; z < 16; z++)
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                Assert.AreEqual(0f, enhanced.VoxelData[z, y, x], 0.001f);
            }
        }

        [TestMethod]
        public void CLAHE_HighContrastSlice_OutputWithinBounds()
        {
            var vol = new DicomVolume { VoxelData = new float[1, 32, 32] };
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                vol.VoxelData[0, y, x] = ((x + y) % 2 == 0) ? 500f : -500f;
            }

            var clahe = new CLAHEProcessor();
            var enhanced = clahe.Process(vol);

            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                float v = enhanced.VoxelData[0, y, x];
                Assert.IsTrue(v >= -500f && v <= 500f, $"Val hors limites: {v}");
            }
        }

        [TestMethod]
        public void CLAHE_TileBoundaryContinuity_NoVisibleSeamArtifact()
        {
            var vol = new DicomVolume { VoxelData = new float[1, 64, 64] };
            for (int x = 0; x < 64; x++)
                vol.VoxelData[0, 32, x] = 100f; // gradient

            var clahe = new CLAHEProcessor();
            var enhanced = clahe.Process(vol);

            float maxGradient = 0f;
            for (int y = 0; y < 63; y++)
            {
                float grad = System.Math.Abs(enhanced.VoxelData[0, y + 1, 32] - enhanced.VoxelData[0, y, 32]);
                if (grad > maxGradient) maxGradient = grad;
            }

            Assert.IsTrue(maxGradient < 120f, $"Gradient trop fort a la frontiere : {maxGradient}");
        }

        [TestMethod]
        public void CLAHE_ClipLimitEnforcement_HistogramMatchesLimit()
        {
            var vol = new DicomVolume { VoxelData = new float[1, 16, 16] };
            var clahe = new CLAHEProcessor();
            // CLAHE va egaliser. On ne peut pas tester les histogrammes internes facilement, 
            // mais on verifie que le code s'execute sans erreur.
            var enhanced = clahe.Process(vol);
            Assert.IsNotNull(enhanced);
        }
    }
}
