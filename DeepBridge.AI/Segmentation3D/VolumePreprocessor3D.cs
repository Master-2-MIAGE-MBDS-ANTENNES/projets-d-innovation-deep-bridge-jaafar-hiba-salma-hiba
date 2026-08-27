using System;
using DeepBridge.Core.Models; // For DicomVolume

namespace DeepBridge.AI.Segmentation3D
{
    public class VolumePreprocessor3D
    {
        private readonly ModelConfiguration _config;

        public VolumePreprocessor3D(ModelConfiguration config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
        }

        public float[,,] Preprocess(DicomVolume volume, out int padZ, out int padY, out int padX)
        {
            if (volume?.VoxelData == null)
                throw new ArgumentNullException(nameof(volume));

            int D = volume.Depth;
            int H = volume.Height;
            int W = volume.Width;

            // Compute padding required to ensure volume is a multiple of patch size
            // or at least as big as patch size
            int targetD = Math.Max(D, _config.PatchSize[0]);
            int targetH = Math.Max(H, _config.PatchSize[1]);
            int targetW = Math.Max(W, _config.PatchSize[2]);

            padZ = targetD - D;
            padY = targetH - H;
            padX = targetW - W;

            float[,,] processed = new float[targetD, targetH, targetW];
            
            float range = _config.MaxHU - _config.MinHU;
            if (range <= 0) range = 1f;

            for (int z = 0; z < targetD; z++)
            {
                for (int y = 0; y < targetH; y++)
                {
                    for (int x = 0; x < targetW; x++)
                    {
                        if (z < D && y < H && x < W)
                        {
                            float val = volume.VoxelData[z, y, x];
                            // Clipping
                            if (val < _config.MinHU) val = _config.MinHU;
                            if (val > _config.MaxHU) val = _config.MaxHU;
                            // Normalisation [0, 1]
                            processed[z, y, x] = (val - _config.MinHU) / range;
                        }
                        else
                        {
                            // Padding background
                            processed[z, y, x] = 0f;
                        }
                    }
                }
            }

            return processed;
        }

        public bool[,,] UnpadMask(bool[,,] paddedMask, int originalD, int originalH, int originalW)
        {
            bool[,,] unpadded = new bool[originalD, originalH, originalW];
            for (int z = 0; z < originalD; z++)
                for (int y = 0; y < originalH; y++)
                    for (int x = 0; x < originalW; x++)
                        unpadded[z, y, x] = paddedMask[z, y, x];
            return unpadded;
        }
    }
}
