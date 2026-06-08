// DeepBridge.Tests/FrangiFilterTests.cs
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DeepBridge.Core.Models;
using DeepBridge.Core.Vesselness;
using DeepBridge.Processing;
using System;

namespace DeepBridge.Tests
{
    [TestClass]
    public class FrangiFilterTests
    {
        // ================================================================
        // Test 1 : toutes les valeurs de sortie dans [0, 1]
        // ================================================================
        [TestMethod]
        public void Frangi_Output_AllValuesInZeroToOne()
        {
            float[,,] vol = CreateSyntheticTube(32, 64, 64);
            double[] spacing = { 0.5, 0.5, 0.5 };

            float[,,] result = FrangiFilter.Apply(vol, spacing, FastParams());

            for (int z = 0; z < 32; z++)
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                    {
                        float v = result[z, y, x];
                        Assert.IsTrue(v >= 0f && v <= 1f,
                            $"Vesselness hors [0,1] = {v:F4} en [{z},{y},{x}]");
                    }
        }

        // ================================================================
        // Test 2 : tube synthetique detecte au centre
        // ================================================================
        [TestMethod]
        public void Frangi_SyntheticTube_Detected()
        {
            float[,,] vol = CreateSyntheticTube(32, 64, 64);
            double[] spacing = { 0.5, 0.5, 0.5 };

            float[,,] result = FrangiFilter.Apply(vol, spacing, FastParams());

            float bestScore = 0f;
            for (int z = 10; z < 22; z++)
                for (int y = 27; y < 37; y++)
                    for (int x = 27; x < 37; x++)
                        if (result[z, y, x] > bestScore) bestScore = result[z, y, x];

            Console.WriteLine($"[Test2] Score max zone centrale = {bestScore:F4}");

            Assert.IsTrue(bestScore > 0.3f,
                $"Score max au centre du tube trop faible : {bestScore:F4}. " +
                $"Attend > 0.3. Verifier BrightVessels=true et normalisation volume.");
        }

        // ================================================================
        // Test 3 : fond uniforme → score quasi nul
        // ================================================================
        [TestMethod]
        public void Frangi_UniformBackground_NearZero()
        {
            float[,,] uniform = new float[20, 20, 20];
            for (int z = 0; z < 20; z++)
                for (int y = 0; y < 20; y++)
                    for (int x = 0; x < 20; x++)
                        uniform[z, y, x] = 0.1f;

            double[] spacing = { 0.5, 0.5, 0.5 };
            float[,,] result = FrangiFilter.Apply(uniform, spacing, FastParams());

            float maxScore = 0f;
            for (int z = 0; z < 20; z++)
                for (int y = 0; y < 20; y++)
                    for (int x = 0; x < 20; x++)
                        if (result[z, y, x] > maxScore) maxScore = result[z, y, x];

            Console.WriteLine($"[Test3] Score max fond uniforme = {maxScore:F4}");

            Assert.IsTrue(maxScore < 0.05f,
                $"Fond uniforme detecte comme vaisseau : {maxScore:F4}. " +
                $"Le terme de bruit (C) ne filtre pas assez le fond uniforme.");
        }

        // ================================================================
        // Test 4 : tube parfait doit scorer > blob spherique
        // ================================================================
        [TestMethod]
        public void Frangi_TubularScoreHigher_Than_BlobScore()
        {
            var p = new FrangiParameters
            {
                Alpha = 0.5,
                Beta = 0.5,
                C = 50.0,
                SigmaMinMm = 1.0,
                SigmaMaxMm = 2.0,
                SigmaStepMm = 1.0,
                BrightVessels = true
            };

            float tubScore = FrangiFilter.ComputeScore(0.001, -100.0, -100.0, p);
            float blobScore = FrangiFilter.ComputeScore(-100.0, -100.0, -100.0, p);

            Console.WriteLine($"[Test4] tubScore={tubScore:F4}, blobScore={blobScore:F4}");

            Assert.IsTrue(tubScore > 0.7f,
                $"Score tube parfait trop faible : {tubScore:F4}. Attend > 0.7. ");

            Assert.IsTrue(blobScore < 0.15f,
                $"Score blob trop eleve : {blobScore:F4}. Attend < 0.15. ");

            Assert.IsTrue(tubScore > blobScore,
                $"Le tube ({tubScore:F4}) doit scorer plus haut que le blob ({blobScore:F4}).");
        }

        // ================================================================
        // Test 5 : performance < 60 secondes sur volume 64x128x128
        // ================================================================
        [TestMethod]
        public void Frangi_Performance_Under60Seconds()
        {
            float[,,] vol = CreateSyntheticTube(64, 128, 128);
            double[] spacing = { 0.5, 0.5, 0.5 };

            var sw = System.Diagnostics.Stopwatch.StartNew();
            FrangiFilter.Apply(vol, spacing, FastParams());
            sw.Stop();

            Console.WriteLine($"[Test5] Temps = {sw.Elapsed.TotalSeconds:F2}s");

            Assert.IsTrue(sw.Elapsed.TotalSeconds < 60,
                $"Trop lent : {sw.Elapsed.TotalSeconds:F1}s (limite 60s).");
        }

        // ================================================================
        // Test 6 : VesselnessProcessor retourne un résultat valide
        // ================================================================
        [TestMethod]
        public void VesselnessProcessor_ReturnsValidResult()
        {
            DicomVolume vol = CreateSyntheticDicomVolume(32, 64, 64);
            var processor = new VesselnessProcessor(FastParams());
            VesselnessResult result = processor.Process(vol, 0f, 1000f, false);

            Assert.IsNotNull(result, "VesselnessResult est null");
            Assert.IsNotNull(result.VesselMap, "VesselMap est null");

            Console.WriteLine($"[Test6] MaxScore={result.MaxScore:F4}, " +
                              $"HighConfidence={result.HighConfidenceVoxels}, " +
                              $"IsValid={result.IsValid}");

            Assert.IsTrue(result.MaxScore > 0f,
                $"MaxScore = {result.MaxScore:F4}. Attend > 0.");

            Assert.IsTrue(result.IsValid,
                $"IsValid=false alors que MaxScore={result.MaxScore:F4}.");
        }

        // ================================================================
        // NOUVEAUX TESTS (CAROTID CTA READINESS)
        // ================================================================

        [TestMethod]
        public void Frangi_AnisotropicSpacing_ScalesCorrectly()
        {
            float[,,] vol = CreateSyntheticTube(32, 64, 64);
            double[] spacing = { 1.0, 0.5, 0.5 }; // z-spacing = 1.0

            float[,,] result = FrangiFilter.Apply(vol, spacing, FastParams());
            float maxScore = GetMaxScore(result);
            
            Assert.IsTrue(maxScore > 0.3f, $"Tube non detecté avec anisotropic spacing: max={maxScore:F4}");
        }

        [TestMethod]
        public void Frangi_BlobAdjacentToTube_VesselStillDetected()
        {
            float[,,] vol = CreateSyntheticTube(32, 64, 64);
            // Ajout blob calcification
            for (int z = 14; z <= 18; z++)
            for (int y = 20; y <= 24; y++)
            for (int x = 20; x <= 24; x++)
                vol[z,y,x] = 1.0f; // forte intensite adjacente au tube (centre 32,32)

            double[] spacing = { 0.5, 0.5, 0.5 };
            float[,,] result = FrangiFilter.Apply(vol, spacing, FastParams());

            // Le tube lui-meme doit rester detecte (score > 0.3)
            float bestScore = 0f;
            for (int z = 10; z < 22; z++)
                for (int y = 30; y < 34; y++)
                    for (int x = 30; x < 34; x++)
                        if (result[z, y, x] > bestScore) bestScore = result[z, y, x];

            Assert.IsTrue(bestScore > 0.3f, $"Le tube n'est plus detecte a cote du blob: max={bestScore:F4}");
        }

        [TestMethod]
        public void Frangi_AllZeroVolume_NoExceptionAllZero()
        {
            float[,,] vol = new float[16, 16, 16];
            double[] spacing = { 0.5, 0.5, 0.5 };
            float[,,] result = FrangiFilter.Apply(vol, spacing, FastParams());

            float maxScore = GetMaxScore(result);
            Assert.AreEqual(0f, maxScore, 0.001f, "Score devrait etre nul sur volume tout a zero.");
        }

        [TestMethod]
        public void Frangi_SingleVoxelVolume_NoIndexOutOfRange()
        {
            float[,,] vol = new float[1, 1, 1];
            vol[0,0,0] = 1.0f;
            double[] spacing = { 0.5, 0.5, 0.5 };
            float[,,] result = FrangiFilter.Apply(vol, spacing, FastParams());

            Assert.AreEqual(1, result.GetLength(0));
            Assert.AreEqual(0f, result[0,0,0], 0.001f);
        }

        // ================================================================
        // Helpers
        // ================================================================

        private static float GetMaxScore(float[,,] result)
        {
            float maxScore = 0f;
            foreach (var v in result) if (v > maxScore) maxScore = v;
            return maxScore;
        }

        private static FrangiParameters FastParams() => new FrangiParameters
        {
            Alpha = 0.5,
            Beta = 0.5,
            C = 0.1,
            SigmaMinMm = 1.0,
            SigmaMaxMm = 3.0,
            SigmaStepMm = 1.0,
            BrightVessels = true
        };

        private static float[,,] CreateSyntheticTube(int D, int H, int W, int radiusPx = 5)
        {
            float[,,] vol = new float[D, H, W];
            int cy = H / 2, cx = W / 2;

            for (int z = 0; z < D; z++)
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        double dist = Math.Sqrt((y - cy) * (y - cy) + (x - cx) * (x - cx));
                        vol[z, y, x] = dist <= radiusPx ? 0.8f : 0.1f;
                    }
            return vol;
        }

        private static DicomVolume CreateSyntheticDicomVolume(int D, int H, int W, int radiusPx = 5)
        {
            float[,,] data = new float[D, H, W];
            int cy = H / 2, cx = W / 2;

            for (int z = 0; z < D; z++)
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                    {
                        double dist = Math.Sqrt((y - cy) * (y - cy) + (x - cx) * (x - cx));
                        data[z, y, x] = dist <= radiusPx ? 800f : 0f; // HU values
                    }

            return new DicomVolume
            {
                VoxelData = data,
                PixelSpacing = 0.5,
                SliceThickness = 0.5
            };
        }
    }
}