using System;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace DeepBridge.AI
{
    /// <summary>
    /// Loads a trained nnU-Net ONNX model and runs carotid segmentation inference
    /// on a 3-D HU volume. When inference fails, the method returns <c>null</c>
    /// so the caller can fall back to the classical Frangi pipeline.
    /// </summary>
    public sealed class InferenceEngine : IDisposable
    {
        // ── Private state ─────────────────────────────────────────────────

        private InferenceSession? _session;
        private readonly string   _modelPath;
        private bool              _disposed;

        // ── Windowing constants (must match Frangi pre-processing) ────────

        /// <summary>Lower bound of the HU window used to normalise input voxels to [0, 1].</summary>
        // TODO: Confirm these values match the windowing used during nnU-Net training
        //       (currently mirrors the Frangi 150-350 HU range).
        private const float HU_WIN_LOW  = 150f;

        /// <summary>Upper bound of the HU window.</summary>
        private const float HU_WIN_HIGH = 350f;

        // ── ONNX tensor names ─────────────────────────────────────────────

        /// <summary>Name of the model's input tensor.</summary>
        // TODO: Replace with the actual input tensor name printed by export_onnx.py.
        //       Run: python scripts/export_onnx.py <checkpoint> <output.onnx>
        private const string INPUT_TENSOR_NAME  = "input";

        /// <summary>Name of the model's output tensor (class logits).</summary>
        // TODO: Replace with the actual output tensor name printed by export_onnx.py.
        private const string OUTPUT_TENSOR_NAME = "output";

        // ── Constructor ───────────────────────────────────────────────────

        /// <summary>
        /// Initialises the ONNX runtime session from a model file on disk.
        /// </summary>
        /// <param name="modelPath">
        /// Absolute or relative path to the exported <c>.onnx</c> file.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="modelPath"/> is null or empty.
        /// </exception>
        public InferenceEngine(string modelPath)
        {
            if (string.IsNullOrWhiteSpace(modelPath))
                throw new ArgumentNullException(nameof(modelPath),
                    "ONNX model path must not be null or empty.");

            _modelPath = modelPath;
            TryLoadSession();
        }

        // ── Public API ────────────────────────────────────────────────────

        /// <summary>
        /// Returns <c>true</c> if the ONNX model was loaded successfully and
        /// the inference session is ready to accept inputs.
        /// </summary>
        public bool IsModelLoaded() => _session is not null;

        /// <summary>
        /// Runs AI-based carotid segmentation on a raw HU volume.
        /// </summary>
        /// <param name="volumeHU">
        /// Raw, unclipped HU volume in layout <c>[Z, Y, X]</c>.
        /// This must be the unwindowed volume — the same data used by
        /// <c>CalcificationDetector</c>, NOT the Frangi-windowed copy.
        /// </param>
        /// <returns>
        /// A <c>bool[Z, Y, X]</c> segmentation mask where <c>true</c>
        /// indicates a carotid voxel (label 1-4 collapsed to binary), or
        /// <c>null</c> if inference failed (caller should fall back to Frangi).
        /// </returns>
        public bool[,,]? Predict(float[,,] volumeHU)
        {
            if (_session is null)
            {
                Log("[InferenceEngine] Session not loaded — returning null (Frangi fallback).");
                return null;
            }

            if (volumeHU is null)
                throw new ArgumentNullException(nameof(volumeHU));

            try
            {
                int D = volumeHU.GetLength(0);
                int H = volumeHU.GetLength(1);
                int W = volumeHU.GetLength(2);

                // ── 1. Pre-process: normalise HU to [0, 1] ────────────────
                float[] flat = Normalise(volumeHU, D, H, W);

                // ── 2. Build input tensor — shape [1, 1, Z, Y, X] ─────────
                // TODO: Confirm channel count with export_onnx.py output.
                //       nnU-Net expects batch=1, channels=1 for single-modality CT.
                int[] dims = new[] { 1, 1, D, H, W };
                var tensor = new DenseTensor<float>(flat, dims);

                var inputs = new NamedOnnxValue[]
                {
                    NamedOnnxValue.CreateFromTensor(INPUT_TENSOR_NAME, tensor)
                };

                // ── 3. Run inference ──────────────────────────────────────
                using IDisposableReadOnlyCollection<DisposableNamedOnnxValue> results
                    = _session.Run(inputs);

                DisposableNamedOnnxValue outputValue = results
                    .FirstOrDefault(r => r.Name == OUTPUT_TENSOR_NAME)
                    ?? results.First(); // graceful fallback if name differs

                // ── 4. Post-process: logits → binary mask ─────────────────
                // Output shape expected: [1, numClasses, Z, Y, X]
                // numClasses = 5 (0=background, 1-4=carotid segments)
                var outputTensor = outputValue.AsTensor<float>();
                bool[,,] mask = BuildBinaryMask(outputTensor, D, H, W);

                Log($"[InferenceEngine] Inference OK — volume [{D},{H},{W}], " +
                    $"mask voxels: {CountTrue(mask):N0}");

                return mask;
            }
            catch (Exception ex)
            {
                Log($"[InferenceEngine] Inference FAILED: {ex.Message}");
                return null; // Signal to caller: use Frangi fallback
            }
        }

        // ── IDisposable ───────────────────────────────────────────────────

        /// <summary>Releases the ONNX runtime session.</summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                _session?.Dispose();
                _session  = null;
                _disposed = true;
            }
        }

        // ── Private helpers ───────────────────────────────────────────────

        /// <summary>
        /// Attempts to load the ONNX model from disk.
        /// Swallows exceptions and leaves <c>_session</c> null on failure.
        /// </summary>
        private void TryLoadSession()
        {
            try
            {
                string resolvedPath = ResolveModelPath(_modelPath);
                if (!System.IO.File.Exists(resolvedPath))
                {
                    Log($"[InferenceEngine] Model file not found: {_modelPath}");
                    return;
                }

                var options = new SessionOptions();
                options.LogVerbosityLevel = 0;

                _session = new InferenceSession(resolvedPath, options);
                Log($"[InferenceEngine] Model loaded successfully: {resolvedPath}");
            }
            catch (Exception ex)
            {
                Log($"[InferenceEngine] Failed to load model: {ex.Message}");
                _session = null;
            }
        }

        /// <summary>
        /// Normalises a 3-D HU array to [0, 1] using the configured window
        /// and returns it as a flat <c>float[]</c> in Z-Y-X row-major order.
        /// </summary>
        private static float[] Normalise(float[,,] volume, int D, int H, int W)
        {
            float range = HU_WIN_HIGH - HU_WIN_LOW;
            if (range <= 0f) range = 1f; // Guard against zero-width window

            float[] flat = new float[D * H * W];
            int idx = 0;

            for (int z = 0; z < D; z++)
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float v = (volume[z, y, x] - HU_WIN_LOW) / range;
                flat[idx++] = Math.Clamp(v, 0f, 1f);
            }

            return flat;
        }

        /// <summary>
        /// Converts raw output logits (shape [1, numClasses, Z, Y, X]) into a
        /// binary mask by taking the argmax over the class dimension and marking
        /// any class &gt; 0 as a carotid voxel.
        /// </summary>
        private static bool[,,] BuildBinaryMask(Tensor<float> tensor, int D, int H, int W)
        {
            // TODO: Confirm numClasses = 5 once the model is exported.
            //       If the model outputs a single-channel sigmoid instead of
            //       multi-class logits, replace argmax with a threshold at 0.5.
            int numClasses = tensor.Dimensions.Length >= 2
                ? tensor.Dimensions[1]
                : 1;

            bool[,,] mask = new bool[D, H, W];

            for (int z = 0; z < D; z++)
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                // Find the class with the highest logit
                int bestClass = 0;
                float bestVal = float.MinValue;

                for (int c = 0; c < numClasses; c++)
                {
                    // Tensor index: [batch=0, class=c, z, y, x]
                    float val = tensor[0, c, z, y, x];
                    if (val > bestVal)
                    {
                        bestVal   = val;
                        bestClass = c;
                    }
                }

                // Any class > 0 is a carotid segment
                mask[z, y, x] = bestClass > 0;
            }

            return mask;
        }

        private static long CountTrue(bool[,,] mask)
        {
            int D = mask.GetLength(0);
            int H = mask.GetLength(1);
            int W = mask.GetLength(2);
            long count = 0;
            for (int z = 0; z < D; z++)
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                if (mask[z, y, x]) count++;
            return count;
        }

        private static void Log(string message)
        {
            Console.WriteLine(message);
            System.Diagnostics.Debug.WriteLine(message);
        }

        private static string ResolveModelPath(string path)
        {
            if (System.IO.File.Exists(path)) return path;

            string fileName = System.IO.Path.GetFileName(path);
            var candidates = new[]
            {
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName),
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", fileName),
                System.IO.Path.Combine(Directory.GetCurrentDirectory(), fileName),
                System.IO.Path.Combine(Directory.GetCurrentDirectory(), "models", fileName),
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "models", fileName),
                System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "models", fileName),
            };

            foreach (var candidate in candidates)
            {
                if (System.IO.File.Exists(candidate))
                    return System.IO.Path.GetFullPath(candidate);
            }

            return path;
        }
    }
}
