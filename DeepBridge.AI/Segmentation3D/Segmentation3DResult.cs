using System;

namespace DeepBridge.AI.Segmentation3D
{
    public class Segmentation3DResult
    {
        public bool[,,]? Mask3D { get; set; }

        /// <summary>Alias for Mask3D, for convenient access.</summary>
        public bool[,,]? Mask => Mask3D;

        public int Width { get; set; }
        public int Height { get; set; }
        public int Depth { get; set; }
        public double SpacingX { get; set; }
        public double SpacingY { get; set; }
        public double SpacingZ { get; set; }
        public string ModelName { get; set; } = string.Empty;
        public long InferenceTimeMs { get; set; }
        public string SegmentationMethod { get; set; } = "AI_3D";
        public bool IsSuccess { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }
}
