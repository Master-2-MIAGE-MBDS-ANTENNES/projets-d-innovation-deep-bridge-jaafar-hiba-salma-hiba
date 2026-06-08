using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Processing;
using System.Linq;

namespace DeepBridge.Tests
{
    [TestClass]
    public class StenosisQuantifierTests
    {
        [TestMethod]
        public void Stenosis_SyntheticStraightTube_LocalConstriction_50Percent()
        {
            int D = 32, H = 64, W = 64;
            bool[,,] mask = new bool[D, H, W];
            float[,,] plaque = new float[D, H, W];
            
            // Tube a gauche (cx=16, cy=32)
            for (int z = 0; z < D; z++)
            {
                // Constriction: rayon = 3px normaux (6mm diam), 1.5px stenosé (3mm diam)
                // si spacing=1mm.
                float radiusPx = (z >= 10 && z <= 20) ? 3.0f : 6.0f; 
                for(int y=0; y<H; y++) for(int x=0; x<32; x++)
                {
                    double dist = System.Math.Sqrt((y-32)*(y-32) + (x-16)*(x-16));
                    if (dist <= radiusPx) mask[z,y,x] = true;
                }
            }

            var vol = new DicomVolume { PixelSpacing = 1.0, SliceThickness = 1.0, VoxelData = new float[D, H, W] };
            var quant = new StenosisQuantifier();
            var results = quant.Compute(mask, plaque, vol);

            var left = results.First(r => r.Side == "Left");
            Assert.AreEqual(50f, left.StenosisPercent, 10f, "Stenosis Left doit etre environ 50%");
        }

        [TestMethod]
        public void Stenosis_SymmetricTube_NoStenosis_0Percent()
        {
            int D = 32, H = 64, W = 64;
            bool[,,] mask = new bool[D, H, W];
            float[,,] plaque = new float[D, H, W];
            
            for (int z = 0; z < D; z++)
            {
                float radiusPx = 3.0f; 
                for(int y=0; y<H; y++) for(int x=0; x<32; x++)
                {
                    double dist = System.Math.Sqrt((y-32)*(y-32) + (x-16)*(x-16));
                    if (dist <= radiusPx) mask[z,y,x] = true;
                }
            }

            var vol = new DicomVolume { PixelSpacing = 1.0, SliceThickness = 1.0, VoxelData = new float[D, H, W] };
            var quant = new StenosisQuantifier();
            var results = quant.Compute(mask, plaque, vol);

            var left = results.First(r => r.Side == "Left");
            Assert.AreEqual(0f, left.StenosisPercent, 1f, "Stenosis Left doit etre 0%");
        }

        [TestMethod]
        public void Stenosis_LeftRightSeparation_TwoDistinctResults()
        {
            int D = 32, H = 64, W = 64;
            bool[,,] mask = new bool[D, H, W];
            float[,,] plaque = new float[D, H, W];
            
            // Left tube
            for (int z = 0; z < D; z++)
            for(int y=0; y<H; y++) for(int x=0; x<32; x++)
            {
                double dist = System.Math.Sqrt((y-32)*(y-32) + (x-16)*(x-16));
                if (dist <= 3.0f) mask[z,y,x] = true;
            }

            // Right tube
            for (int z = 0; z < D; z++)
            for(int y=0; y<H; y++) for(int x=32; x<64; x++)
            {
                double dist = System.Math.Sqrt((y-32)*(y-32) + (x-48)*(x-48));
                if (dist <= 2.0f) mask[z,y,x] = true;
            }

            var vol = new DicomVolume { PixelSpacing = 1.0, SliceThickness = 1.0, VoxelData = new float[D, H, W] };
            var quant = new StenosisQuantifier();
            var results = quant.Compute(mask, plaque, vol);

            Assert.AreEqual(2, results.Count);
            Assert.IsTrue(results.Any(r => r.Side == "Left"));
            Assert.IsTrue(results.Any(r => r.Side == "Right"));
        }

        [TestMethod]
        public void Stenosis_AnisotropicSpacing_MeasurementsCorrect()
        {
            int D = 32, H = 64, W = 64;
            bool[,,] mask = new bool[D, H, W];
            float[,,] plaque = new float[D, H, W];
            
            // Tube elliptique en voxels, mais circulaire en mm (spacing 0.5x1.0)
            // disons rx = 6 px (3mm), ry = 3 px (3mm)
            for (int z = 0; z < D; z++)
            for(int y=0; y<H; y++) for(int x=0; x<32; x++)
            {
                double dist = System.Math.Sqrt( ((y-32)*0.5)*((y-32)*0.5) + ((x-16)*0.5)*((x-16)*0.5) );
                if (dist <= 3.0) mask[z,y,x] = true;
            }

            var vol = new DicomVolume { PixelSpacing = 0.5, SliceThickness = 1.0, VoxelData = new float[D, H, W] }; // x spacing is 0.5, wait, the model assumes PixelSpacing is for both X and Y.
            // PixelSpacing applies to both X and Y. "Anisotropic voxel spacing (0.5×0.5×1.0mm) -> diameter measurements in mm correct". Z is 1.0.
            vol.PixelSpacing = 0.5;
            vol.SliceThickness = 1.0;

            var quant = new StenosisQuantifier();
            var results = quant.Compute(mask, plaque, vol);

            var left = results.First(r => r.Side == "Left");
            Assert.AreEqual(6.0f, left.DistalDiameterMm, 1.5f);
        }

        [TestMethod]
        public void Stenosis_PlaqueOcclusion_100Percent()
        {
            int D = 32, H = 64, W = 64;
            bool[,,] mask = new bool[D, H, W];
            float[,,] plaque = new float[D, H, W];
            
            for (int z = 0; z < D; z++)
            for(int y=0; y<H; y++) for(int x=0; x<32; x++)
            {
                double dist = System.Math.Sqrt((y-32)*(y-32) + (x-16)*(x-16));
                if (dist <= 3.0f)
                {
                    if (z >= 15 && z <= 17) 
                    {
                        plaque[z,y,x] = 1.0f; // Occlusion
                    }
                    else
                    {
                        mask[z,y,x] = true;
                    }
                }
            }

            var vol = new DicomVolume { PixelSpacing = 1.0, SliceThickness = 1.0, VoxelData = new float[D, H, W] };
            var quant = new StenosisQuantifier();
            var results = quant.Compute(mask, plaque, vol);

            var left = results.First(r => r.Side == "Left");
            Assert.AreEqual(100f, left.StenosisPercent, 1f, "Occlusion complete doit donner 100%");
        }
    }
}
