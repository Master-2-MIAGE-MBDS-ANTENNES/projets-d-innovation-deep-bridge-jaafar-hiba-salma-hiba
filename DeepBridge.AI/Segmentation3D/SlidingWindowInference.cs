using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace DeepBridge.AI.Segmentation3D
{
    /// <summary>
    /// Performs 3D sliding-window inference over a preprocessed float volume.
    /// 
    /// Multi-class output: uses argmax across all C classes per voxel.
    ///   A voxel belongs to the target class if argmax == TargetClassIndex.
    /// 
    /// Single-channel output: applies sigmoid > 0.5 threshold.
    /// 
    /// The volume is NEVER converted to 2D slices — it remains a true 3D tensor [1,1,D,H,W].
    /// </summary>
    public class SlidingWindowInference
    {
        private readonly ModelConfiguration _config;
        private InferenceSession? _session;

        public SlidingWindowInference(ModelConfiguration config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
        }

        /// <summary>
        /// Loads the ONNX model from disk.
        /// Returns false (without throwing) if the file is missing or the model is incompatible.
        /// </summary>
        public bool TryLoadModel()
        {
            try
            {
                if (!System.IO.File.Exists(_config.ModelPath))
                    return false;

                var options = new SessionOptions();
                options.AppendExecutionProvider_CPU();
                options.LogVerbosityLevel = 4; // Fatal only — suppress verbose ONNX logs

                _session = new InferenceSession(_config.ModelPath, options);

                // Validate that the session exposes at least one input and one output
                if (!_session.InputMetadata.Any() || !_session.OutputMetadata.Any())
                {
                    _session.Dispose();
                    _session = null;
                    return false;
                }

                // Update config dynamically from model metadata
                var firstInput = _session.InputMetadata.First();
                _config.InputName = firstInput.Key;

                // Typical input shape [Batch, Channels, D, H, W]
                var inShape = firstInput.Value.Dimensions;
                if (inShape.Length == 5)
                {
                    _config.InputDimensions = inShape;
                    // If spatial dimensions are defined (>0), use them as PatchSize
                    if (inShape[2] > 0 && inShape[3] > 0 && inShape[4] > 0)
                    {
                        _config.PatchSize = new[] { inShape[2], inShape[3], inShape[4] };
                        // Automatically set 50% overlap for new patch size
                        _config.Overlap = new[] { inShape[2] / 2, inShape[3] / 2, inShape[4] / 2 };
                    }
                }

                var firstOutput = _session.OutputMetadata.First();
                _config.OutputName = firstOutput.Key;

                var outShape = firstOutput.Value.Dimensions;
                if (outShape.Length >= 2 && outShape[1] > 0)
                {
                    _config.NumClasses = outShape[1];
                }

                return true;
            }
            catch
            {
                if (_session != null)
                {
                    _session.Dispose();
                    _session = null;
                }
                return false;
            }
        }

        /// <summary>
        /// Runs sliding-window 3D inference on a preprocessed volume.
        /// The volume must already be normalised (output of VolumePreprocessor3D.Preprocess).
        /// Returns a binary bool[D,H,W] mask where true == target class.
        /// </summary>
        public bool[,,] Infer(float[,,] volume)
        {
            if (_session == null)
                throw new InvalidOperationException("Model session is not loaded. Call TryLoadModel() first.");

            int D = volume.GetLength(0);
            int H = volume.GetLength(1);
            int W = volume.GetLength(2);

            int pD = _config.PatchSize[0];
            int pH = _config.PatchSize[1];
            int pW = _config.PatchSize[2];

            int strideD = Math.Max(1, pD - _config.Overlap[0]);
            int strideH = Math.Max(1, pH - _config.Overlap[1]);
            int strideW = Math.Max(1, pW - _config.Overlap[2]);

            // For multi-class: accumulate per-class scores; for single-channel: accumulate probability
            // We store NumClasses channels of accumulators.
            int numClasses = _config.NumClasses;
            float[,,,] scoreAccumulator = new float[numClasses, D, H, W];
            int[,,]    countAccumulator = new int[D, H, W];

            for (int z = 0; z <= D - pD; z += strideD)
            {
                for (int y = 0; y <= H - pH; y += strideH)
                {
                    for (int x = 0; x <= W - pW; x += strideW)
                    {
                        float[] patchData = ExtractPatch(volume, z, y, x, pD, pH, pW);

                        // Input shape: [Batch=1, Channel=1, D, H, W]
                        var inputTensor = new DenseTensor<float>(patchData, new[] { 1, 1, pD, pH, pW });
                        var inputs = new List<NamedOnnxValue>
                        {
                            NamedOnnxValue.CreateFromTensor(_config.InputName, inputTensor)
                        };

                        using var results = _session.Run(inputs);

                        // Prefer named output; fall back to first output
                        var outputValue = results.FirstOrDefault(r => r.Name == _config.OutputName)
                                         ?? results.First();
                        var outputTensor = outputValue.AsTensor<float>();

                        AccumulatePatch(outputTensor, scoreAccumulator, countAccumulator,
                                        z, y, x, pD, pH, pW, numClasses);
                    }
                }
            }

            return BuildMask(scoreAccumulator, countAccumulator, D, H, W, numClasses);
        }

        // ----------------------------------------------------------------
        // Private helpers
        // ----------------------------------------------------------------

        private static float[] ExtractPatch(float[,,] volume,
            int startZ, int startY, int startX,
            int pD, int pH, int pW)
        {
            float[] patch = new float[pD * pH * pW];
            int idx = 0;
            for (int z = 0; z < pD; z++)
                for (int y = 0; y < pH; y++)
                    for (int x = 0; x < pW; x++)
                        patch[idx++] = volume[startZ + z, startY + y, startX + x];
            return patch;
        }

        private static void AccumulatePatch(
            Tensor<float> outputTensor,
            float[,,,] scoreAcc,
            int[,,] countAcc,
            int startZ, int startY, int startX,
            int pD, int pH, int pW,
            int numClasses)
        {
            // Actual number of channels in this output tensor
            int actualClasses = outputTensor.Dimensions.Length >= 2
                                ? outputTensor.Dimensions[1]
                                : 1;

            for (int z = 0; z < pD; z++)
            {
                for (int y = 0; y < pH; y++)
                {
                    for (int x = 0; x < pW; x++)
                    {
                        int gz = startZ + z;
                        int gy = startY + y;
                        int gx = startX + x;

                        for (int c = 0; c < numClasses && c < actualClasses; c++)
                        {
                            float score = actualClasses > 1
                                ? outputTensor[0, c, z, y, x]
                                : outputTensor[0, 0, z, y, x];

                            scoreAcc[c, gz, gy, gx] += score;
                        }

                        countAcc[gz, gy, gx]++;
                    }
                }
            }
        }

        private bool[,,] BuildMask(
            float[,,,] scoreAcc,
            int[,,] countAcc,
            int D, int H, int W,
            int numClasses)
        {
            int targetClass = Math.Min(_config.TargetClassIndex, numClasses - 1);
            bool[,,] mask = new bool[D, H, W];

            for (int z = 0; z < D; z++)
            {
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        int cnt = Math.Max(1, countAcc[z, y, x]);

                        if (numClasses == 1)
                        {
                            // Single-channel binary segmentation: apply sigmoid then threshold
                            float logit = scoreAcc[0, z, y, x] / cnt;
                            float sigmoid = 1f / (1f + (float)Math.Exp(-logit));
                            mask[z, y, x] = sigmoid > 0.5f;
                        }
                        else
                        {
                            // Multi-class: argmax across averaged class scores
                            int argmaxClass = 0;
                            float maxScore = float.MinValue;
                            for (int c = 0; c < numClasses; c++)
                            {
                                float avg = scoreAcc[c, z, y, x] / cnt;
                                if (avg > maxScore)
                                {
                                    maxScore = avg;
                                    argmaxClass = c;
                                }
                            }
                            mask[z, y, x] = argmaxClass == targetClass;
                        }
                    }
                }
            }

            return mask;
        }
    }
}
