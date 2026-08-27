using System;

namespace DeepBridge.AI.Segmentation3D
{
    public class MaskPostProcessor
    {
        public bool[,,] Process(bool[,,] mask)
        {
            // For now, pass-through.
            // In a full implementation, add 3D connected components to keep only the largest mask object (the carotids).
            return mask;
        }
    }
}
