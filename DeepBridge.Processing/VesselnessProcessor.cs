// DeepBridge.Processing/VesselnessProcessor.cs
using System;
using DeepBridge.Core.Models;
using DeepBridge.Core.Vesselness;

namespace DeepBridge.Processing
{
    /// <summary>
    /// Étape 3 du pipeline DeepBridge : applique le filtre de Frangi
    /// pour détecter les carotides sur le volume prétraité.
    /// S'insère entre HUProcessor (étape 2) et la segmentation IA (étape 4).
    /// </summary>
    public class VesselnessProcessor
    {
        private readonly FrangiParameters _params;

        /// <summary>
        /// Constructeur avec paramètres personnalisés.
        /// </summary>
        public VesselnessProcessor(FrangiParameters? parameters = null)
        {
            _params = parameters ?? FrangiParameters.ForCarotids();
        }

        // ── Méthode principale ────────────────────────────────────

        /// <summary>
        /// Calcule la carte de Vesselness avec prétraitement CLAHE.
        /// </summary>
        public VesselnessResult Process(DicomVolume volume, float minHU, float maxHU, bool useMedian)
        {
            Console.WriteLine("[VesselnessProcessor] Démarrage du filtre de Frangi...");
            var sw = System.Diagnostics.Stopwatch.StartNew();

            // ── Guard Assertions ──────────────────────────────
            if (volume.PixelSpacing <= 0 || volume.SliceThickness <= 0)
                throw new ArgumentException($"Invalid DICOM spacing: {Math.Min(volume.PixelSpacing, volume.SliceThickness)}mm");
            if (volume.Depth < 32 || volume.Height < 32 || volume.Width < 32)
                throw new ArgumentException($"Volume too small: {volume.Width}×{volume.Height}×{volume.Depth}");

            float volMinHU = float.MaxValue;
            float volMaxHU = float.MinValue;
            long invalidCount = 0;
            long totalVoxels = (long)volume.Depth * volume.Height * volume.Width;

            for (int z = 0; z < volume.Depth; z++)
            for (int y = 0; y < volume.Height; y++)
            for (int x = 0; x < volume.Width; x++)
            {
                float v = volume.VoxelData[z, y, x];
                if (float.IsNaN(v) || float.IsInfinity(v))
                {
                    invalidCount++;
                }
                else
                {
                    if (v < volMinHU) volMinHU = v;
                    if (v > volMaxHU) volMaxHU = v;
                }
            }

            float invalidPct = (float)invalidCount / totalVoxels * 100f;
            if (invalidPct > 30f)
                throw new ArgumentException($"Corrupt volume: {invalidPct:F1}% invalid voxels");

            if (volMinHU > 1000f || volMaxHU < -1500f)
                throw new ArgumentException($"Suspect HU range: min={volMinHU} max={volMaxHU}, check RescaleSlope/Intercept");

            // ── Prétraitement CLAHE ──────────────────────────────
            var clahe = new CLAHEProcessor();
            var enhancedVolume = clahe.Process(volume);

            // ── Windowing et Filtrage (HUProcessor) ────────────────
            var huProc = new DeepBridge.Core.Services.HUProcessor(enhancedVolume, useMedian, minHU, maxHU);
            //float[,,] normalizedVolume = huProc.ApplyVascularWindowing(); // ANCIEN: Fenêtre HU fixe [-100, 500]

            // FIX: Appliquer un windowing dynamique basé sur les seuils de l'UI (minHU, maxHU)
            // pour s'adapter aux données réelles, puis normaliser le volume pour Frangi.
            float[,,] filteredVolume = huProc.FilteredVolume; // Utiliser le volume déjà filtré (médian/gaussien)
            int D = filteredVolume.GetLength(0);
            int H = filteredVolume.GetLength(1);
            int W = filteredVolume.GetLength(2);
            float[,,] normalizedVolume = new float[D, H, W];
            float windowRange = maxHU - minHU;
            if (windowRange <= 0) windowRange = 1; // Éviter la division par zéro

            System.Threading.Tasks.Parallel.For(0, D, z => {
                for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float v = filteredVolume[z, y, x];
                    float normalized = (v - minHU) / windowRange;
                    // Clamp [0, 1]
                    normalizedVolume[z, y, x] = Math.Max(0f, Math.Min(1f, normalized));
                }
            });

            double[] spacingMm = { volume.SliceThickness, volume.PixelSpacing, volume.PixelSpacing };

            // ── Appel du filtre de Frangi ─────────────────────────
            float[,,] vesselness = FrangiFilter.Apply(
                normalizedVolume,
                spacingMm,
                _params);

            sw.Stop();

            // ── Calcul des métriques ──────────────────────────────
            float maxScore  = 0f;
            float meanScore = 0f;
            int   voxelCount = 0;
            D = vesselness.GetLength(0);
            H = vesselness.GetLength(1);
            W = vesselness.GetLength(2);

            for (int z = 0; z < D; z++)
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float v = vesselness[z,y,x];
                if (v > maxScore) maxScore = v;
                meanScore += v;
                voxelCount++;
            }
            meanScore /= voxelCount;

            // ── Création du résultat ──────────────────────────────
            var result = new VesselnessResult
            {
                VesselMap       = vesselness,
                ProcessingTimeS = sw.Elapsed.TotalSeconds,
                MaxScore        = maxScore,
                MeanScore       = meanScore,
                HighConfidenceVoxels = CountAboveThreshold(vesselness, 0.5f),
                IsValid = maxScore > 0.3f  // au moins un vaisseau détecté
            };

            Console.WriteLine(
                $"[VesselnessProcessor] Terminé en {result.ProcessingTimeS:F1}s | " +
                $"Max={maxScore:F3} | Voxels>0.5 = {result.HighConfidenceVoxels}");

            return result;
        }

        // ── Seuillage pour export binaire ─────────────────────────

        /// <summary>
        /// Convertit la carte de Vesselness en masque binaire.
        /// Seuil recommandé : 0.15 (équilibre sensibilité/spécificité).
        /// </summary>
        public static bool[,,] Threshold(float[,,] vesselMap, float threshold = 0.15f)
        {
            int D = vesselMap.GetLength(0);
            int H = vesselMap.GetLength(1);
            int W = vesselMap.GetLength(2);
            bool[,,] mask = new bool[D, H, W];
            System.Threading.Tasks.Parallel.For(0, D, z => {
                for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    mask[z,y,x] = vesselMap[z,y,x] > threshold;
            });
            return mask;
        }

        // ── Helpers privés ────────────────────────────────────────

        private static int CountAboveThreshold(float[,,] v, float t)
        {
            int count = 0;
            int D=v.GetLength(0), H=v.GetLength(1), W=v.GetLength(2);
            for (int z=0;z<D;z++) for (int y=0;y<H;y++) for (int x=0;x<W;x++)
                if (v[z,y,x] > t) count++;
            return count;
        }
    }

    // ── Modèle de résultat ────────────────────────────────────────

    public class VesselnessResult
    {
        /// <summary>Carte de Vesselness float[,,] ∈ [0,1]</summary>
        public float[,,] VesselMap       { get; set; } = new float[0,0,0];

        /// <summary>Temps de calcul total en secondes</summary>
        public double ProcessingTimeS    { get; set; }

        /// <summary>Score maximum atteint (0 = aucun vaisseau détecté)</summary>
        public float  MaxScore           { get; set; }

        /// <summary>Score moyen sur tout le volume</summary>
        public float  MeanScore          { get; set; }

        /// <summary>Nombre de voxels avec score > 0.5 (haute confiance)</summary>
        public int    HighConfidenceVoxels { get; set; }

        /// <summary>true si au moins un vaisseau a été détecté</summary>
        public bool   IsValid            { get; set; }
    }
}
