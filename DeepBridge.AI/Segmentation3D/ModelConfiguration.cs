using System;

namespace DeepBridge.AI.Segmentation3D
{
    public class ModelConfiguration
    {
        public string ModelPath { get; set; } = "models/deepbridge_carotids.onnx";
        public string InputName { get; set; } = "input";
        public string OutputName { get; set; } = "output";
        public int[] InputDimensions { get; set; } = new[] { 1, 1, 96, 96, 96 }; // Batch, Channel, D, H, W
        public int NumClasses { get; set; } = 3; // 0 = background, 1 = ICA/CCA, 2 = ECA
        public int[] PatchSize { get; set; } = new[] { 96, 96, 96 };
        public int[] Overlap { get; set; } = new[] { 48, 48, 48 }; // 50% overlap
        public float MinHU { get; set; } = -100f;
        public float MaxHU { get; set; } = 800f;
        public double[] TargetSpacing { get; set; } = new[] { 1.0, 1.0, 1.0 }; // Target isotropic spacing in mm
        public int TargetClassIndex { get; set; } = 1; // Class index to treat as carotid mask

        public static ModelConfiguration Default()
        {
            string modelPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "deepbridge_carotids.onnx");
            return new ModelConfiguration { ModelPath = modelPath };
        }
    }
}
