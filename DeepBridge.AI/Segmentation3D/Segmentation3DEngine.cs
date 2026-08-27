using System;
using System.Diagnostics;
using System.IO;
using DeepBridge.Core.Models;

namespace DeepBridge.AI.Segmentation3D
{
    public class Segmentation3DEngine
    {
        private readonly ModelConfiguration _config;
        private readonly SlidingWindowInference _inference;
        private readonly VolumePreprocessor3D _preprocessor;
        private readonly MaskPostProcessor _postProcessor;

        /// <summary>Default constructor using built-in model path convention.</summary>
        public Segmentation3DEngine()
            : this(ModelConfiguration.Default())
        {
        }

        public Segmentation3DEngine(ModelConfiguration config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _inference = new SlidingWindowInference(_config);
            _preprocessor = new VolumePreprocessor3D(_config);
            _postProcessor = new MaskPostProcessor();
        }

        public bool IsModelAvailable()
        {
            return _inference.TryLoadModel();
        }

        public Segmentation3DResult Run(DicomVolume volume)
        {
            var result = new Segmentation3DResult
            {
                ModelName = _config.ModelPath,
                SegmentationMethod = "AI_3D"
            };

            if (volume == null || volume.VoxelData == null)
            {
                result.IsSuccess = false;
                result.ErrorMessage = "DicomVolume is null or empty.";
                return result;
            }

            try
            {
                var sw = Stopwatch.StartNew();

                // 1. Preprocess
                float[,,] paddedVolume = _preprocessor.Preprocess(volume, out int padZ, out int padY, out int padX);

                // 2. Inference
                bool[,,] paddedMask = _inference.Infer(paddedVolume);

                // 3. Unpad
                bool[,,] rawMask = _preprocessor.UnpadMask(paddedMask, volume.Depth, volume.Height, volume.Width);

                // 4. Postprocess
                bool[,,] finalMask = _postProcessor.Process(rawMask);

                sw.Stop();

                result.Mask3D = finalMask;
                result.Width = volume.Width;
                result.Height = volume.Height;
                result.Depth = volume.Depth;
                result.SpacingX = volume.PixelSpacing;
                result.SpacingY = volume.PixelSpacing;
                result.SpacingZ = volume.SliceThickness;
                result.InferenceTimeMs = sw.ElapsedMilliseconds;
                result.IsSuccess = true;
            }
            catch (Exception ex)
            {
                result.IsSuccess = false;
                result.ErrorMessage = ex.Message;
            }

            return result;
        }
    }
}
