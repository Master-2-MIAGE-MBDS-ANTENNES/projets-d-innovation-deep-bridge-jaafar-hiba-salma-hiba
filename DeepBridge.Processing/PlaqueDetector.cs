using System;
using System.Threading.Tasks;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing
{
    public class PlaqueDetector
    {
        private readonly PlaqueDetectionOptions _options;

        public PlaqueDetector()
        {
            _options = new PlaqueDetectionOptions();
        }

        public PlaqueDetector(PlaqueDetectionOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        /// <summary>
        /// Détecte les plaques calcifiées dans un volume DICOM.
        /// Applique un seuillage (basé sur PlaqueDetectionOptions) puis une fermeture morphologique (3x3x3).
        /// </summary>
        /// <param name="volume">Volume DICOM d'entrée (avant CLAHE).</param>
        /// <returns>Masque binaire des plaques sous forme de float[,,] (1.0f = plaque).</returns>
        public float[,,] Detect(DicomVolume volume)
        {
            int D = volume.Depth;
            int H = volume.Height;
            int W = volume.Width;
            float[,,] mask = new float[D, H, W];

            Parallel.For(0, D, z =>
            {
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        float val = volume.VoxelData[z, y, x];
                        if (val >= _options.MinHU && val <= _options.MaxHU)
                        {
                            mask[z, y, x] = 1.0f;
                        }
                    }
                }
            });

            float[,,] dilated = MorphologicalOperation(mask, D, H, W, true);
            float[,,] closed = MorphologicalOperation(dilated, D, H, W, false);

            return closed;
        }

        private float[,,] MorphologicalOperation(float[,,] input, int D, int H, int W, bool isDilation)
        {
            float[,,] output = new float[D, H, W];

            Parallel.For(0, D, z =>
            {
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        bool conditionMet = false;

                        for (int dz = -1; dz <= 1; dz++)
                        {
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    int nz = z + dz;
                                    int ny = y + dy;
                                    int nx = x + dx;

                                    if (nz >= 0 && nz < D && ny >= 0 && ny < H && nx >= 0 && nx < W)
                                    {
                                        float val = input[nz, ny, nx];
                                        if (isDilation)
                                        {
                                            if (val > 0.5f) { conditionMet = true; break; }
                                        }
                                        else
                                        {
                                            if (val < 0.5f) { conditionMet = true; break; }
                                        }
                                    }
                                    else if (!isDilation)
                                    {
                                        conditionMet = true;
                                        break;
                                    }
                                }
                                if (conditionMet) break;
                            }
                            if (conditionMet) break;
                        }

                        if (isDilation)
                            output[z, y, x] = conditionMet ? 1.0f : 0.0f;
                        else
                            output[z, y, x] = conditionMet ? 0.0f : 1.0f;
                    }
                }
            });

            return output;
        }
    }
}
