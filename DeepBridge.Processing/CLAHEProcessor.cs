using System;
using System.Threading.Tasks;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing
{
    public class CLAHEProcessor
    {
        /// <summary>
        /// Applique l'algorithme CLAHE 2D (tranche par tranche) sur un volume DICOM.
        /// </summary>
        /// <param name="inputVolume">Volume DICOM d'entrée (en HU).</param>
        /// <returns>Nouveau volume DICOM avec contraste amélioré.</returns>
        public DicomVolume Process(DicomVolume inputVolume)
        {
            int D = inputVolume.Depth;
            int H = inputVolume.Height;
            int W = inputVolume.Width;

            float[,,] enhancedData = new float[D, H, W];

            Parallel.For(0, D, 
                () => (new int[8, 8, 256], new float[8, 8, 256]),
                (z, loopState, localBuffers) =>
                {
                    ProcessSlice(inputVolume.VoxelData, enhancedData, z, H, W, localBuffers.Item1, localBuffers.Item2);
                    return localBuffers;
                },
                _ => { }
            );

            return new DicomVolume
            {
                PatientID = inputVolume.PatientID,
                PatientAge = inputVolume.PatientAge,
                PatientSex = inputVolume.PatientSex,
                StudyDate = inputVolume.StudyDate,
                Modality = inputVolume.Modality,
                RescaleSlope = inputVolume.RescaleSlope,
                RescaleIntercept = inputVolume.RescaleIntercept,
                KVP = inputVolume.KVP,
                PixelSpacing = inputVolume.PixelSpacing,
                SliceThickness = inputVolume.SliceThickness,
                VoxelData = enhancedData
            };
        }

        private void ProcessSlice(float[,,] input, float[,,] output, int z, int H, int W, int[,,] histograms, float[,,] cdf)
        {
            float minHU = float.MaxValue;
            float maxHU = float.MinValue;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    float val = input[z, y, x];
                    if (val < minHU) minHU = val;
                    if (val > maxHU) maxHU = val;
                }
            }

            if (minHU == maxHU)
            {
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        output[z, y, x] = input[z, y, x];
                return;
            }

            int numBins = 256;
            int tilesX = 8, tilesY = 8;
            int tileW = W / tilesX;
            int tileH = H / tilesY;
            float clipLimit = 2.0f;
            float range = maxHU - minHU;
            float binSize = range / numBins;

            Array.Clear(histograms, 0, histograms.Length);

            for (int ty = 0; ty < tilesY; ty++)
            {
                for (int tx = 0; tx < tilesX; tx++)
                {
                    int startY = ty * tileH, startX = tx * tileW;
                    int endY = (ty == tilesY - 1) ? H : startY + tileH;
                    int endX = (tx == tilesX - 1) ? W : startX + tileW;

                    for (int y = startY; y < endY; y++)
                    {
                        for (int x = startX; x < endX; x++)
                        {
                            int bin = (int)((input[z, y, x] - minHU) / binSize);
                            if (bin >= numBins) bin = numBins - 1;
                            histograms[ty, tx, bin]++;
                        }
                    }
                }
            }

            int tileArea = tileW * tileH;
            int clipLimitCount = (int)(clipLimit * tileArea / numBins);
            if (clipLimitCount < 1) clipLimitCount = 1;

            Array.Clear(cdf, 0, cdf.Length);

            for (int ty = 0; ty < tilesY; ty++)
            {
                for (int tx = 0; tx < tilesX; tx++)
                {
                    int excess = 0;
                    for (int b = 0; b < numBins; b++)
                    {
                        if (histograms[ty, tx, b] > clipLimitCount)
                        {
                            excess += histograms[ty, tx, b] - clipLimitCount;
                            histograms[ty, tx, b] = clipLimitCount;
                        }
                    }

                    int binIncr = excess / numBins;
                    int upper = excess % numBins;

                    for (int b = 0; b < numBins; b++)
                    {
                        histograms[ty, tx, b] += binIncr;
                        if (b < upper) histograms[ty, tx, b]++;
                    }

                    int sum = 0;
                    for (int b = 0; b < numBins; b++)
                    {
                        sum += histograms[ty, tx, b];
                        cdf[ty, tx, b] = (float)sum / tileArea;
                    }
                }
            }

            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    float val = input[z, y, x];
                    int bin = (int)((val - minHU) / binSize);
                    if (bin >= numBins) bin = numBins - 1;

                    float tx = ((float)x / tileW) - 0.5f;
                    float ty = ((float)y / tileH) - 0.5f;

                    int x1 = (int)Math.Floor(tx);
                    int y1 = (int)Math.Floor(ty);
                    int x2 = x1 + 1;
                    int y2 = y1 + 1;

                    float fx = tx - x1;
                    float fy = ty - y1;

                    x1 = Math.Max(0, Math.Min(x1, tilesX - 1));
                    x2 = Math.Max(0, Math.Min(x2, tilesX - 1));
                    y1 = Math.Max(0, Math.Min(y1, tilesY - 1));
                    y2 = Math.Max(0, Math.Min(y2, tilesY - 1));

                    float v11 = cdf[y1, x1, bin];
                    float v12 = cdf[y1, x2, bin];
                    float v21 = cdf[y2, x1, bin];
                    float v22 = cdf[y2, x2, bin];

                    float interp = v11 * (1.0f - fx) * (1.0f - fy) +
                                   v12 * fx * (1.0f - fy) +
                                   v21 * (1.0f - fx) * fy +
                                   v22 * fx * fy;

                    output[z, y, x] = minHU + interp * range;
                }
            }
        }
    }
}
