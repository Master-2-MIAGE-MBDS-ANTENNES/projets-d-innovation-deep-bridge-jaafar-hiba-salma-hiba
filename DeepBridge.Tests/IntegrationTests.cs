using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Core.Vesselness;
using DeepBridge.Processing;
using System.Linq;

namespace DeepBridge.Tests
{
    [TestClass]
    public class IntegrationTests
    {
        [TestMethod]
        public void FullPipeline_SyntheticCarotidVolume_ProducesValidStenosisResult()
        {
            // Build 128x128x256 volume, HU -500 background
            // Two parallel tubes (left/right carotid), diameter 6mm,
            // one with 4mm constriction at z=128 (stenosis ~33%)
            // One calcified plaque HU=450 adjacent to constriction
            
            int D = 256, H = 128, W = 128;
            float[,,] data = new float[D, H, W];
            
            for (int z = 0; z < D; z++)
            for(int y = 0; y < H; y++)
            for(int x = 0; x < W; x++)
            {
                data[z, y, x] = -500f; // bg
            }

            // Tube gauche: pas de stenose, diametre 6mm (rayon 3mm)
            for (int z = 0; z < D; z++)
            for(int y = 0; y < H; y++)
            for(int x = 0; x < W/2; x++)
            {
                double dist = System.Math.Sqrt((y - 64) * (y - 64) + (x - 32) * (x - 32));
                if (dist <= 6.0) data[z, y, x] = 300f; // Sang
            }

            // Tube droit: stenose à 33% au centre (diametre 4mm -> rayon 2mm)
            for (int z = 0; z < D; z++)
            for(int y = 0; y < H; y++)
            for(int x = W/2; x < W; x++)
            {
                double dist = System.Math.Sqrt((y - 64) * (y - 64) + (x - 96) * (x - 96));
                double radius = (z >= 120 && z <= 136) ? 4.0 : 6.0; // 33% stenose
                if (dist <= radius) data[z, y, x] = 300f; // Sang
            }

            // Plaque calcifiee HU=450 adjacente a la stenose
            for (int z = 124; z <= 132; z++)
            for(int y = 60; y <= 68; y++)
            for(int x = 90; x <= 93; x++) // bord gauche du tube droit
            {
                data[z, y, x] = 450f;
            }

            var vol = new DicomVolume
            {
                VoxelData = data,
                PixelSpacing = 1.0,
                SliceThickness = 1.0
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();

            // 1. VesselnessProcessor (includes CLAHE and windowing)
            var vesselProc = new VesselnessProcessor(new FrangiParameters {
                Alpha = 0.5, Beta = 0.5, C = 0.1, 
                SigmaMinMm = 1.0, SigmaMaxMm = 3.0, SigmaStepMm = 1.0, 
                BrightVessels = true 
            });
            var vesselResult = vesselProc.Process(vol, 150f, 350f, false);
            var vesselMask = VesselnessProcessor.Threshold(vesselResult.VesselMap, 0.15f);

            // 2. PlaqueDetector
            var plaqueProc = new PlaqueDetector();
            var plaqueMask = plaqueProc.Detect(vol);

            // 3. StenosisQuantifier
            var quant = new StenosisQuantifier();
            var stenosisResults = quant.Compute(vesselMask, plaqueMask, vol);

            sw.Stop();
            System.Console.WriteLine($"[IntegrationTest] Execution time: {sw.Elapsed.TotalSeconds:F2}s");

            Assert.IsTrue(sw.Elapsed.TotalSeconds < 30, "Execution time > 30s");

            Assert.AreEqual(2, stenosisResults.Count);
            
            var left = stenosisResults.First(r => r.Side == "Left");
            var right = stenosisResults.First(r => r.Side == "Right");

            Assert.IsTrue(left.StenosisPercent < 5f, $"Left stenosis must be < 5%, got {left.StenosisPercent}%");
            Assert.IsTrue(right.StenosisPercent >= 25f && right.StenosisPercent <= 45f, 
                $"Right stenosis must be between 25% and 45%, got {right.StenosisPercent}%");

            // Verify plaque was detected
            int plaqueCount = 0;
            for (int z = 0; z < D; z++)
            for(int y = 0; y < H; y++)
            for(int x = 0; x < W; x++)
            {
                if (plaqueMask[z, y, x] > 0.5f) plaqueCount++;
            }
            Assert.IsTrue(plaqueCount > 0, "Plaque mask is empty");
        }
    }
}
