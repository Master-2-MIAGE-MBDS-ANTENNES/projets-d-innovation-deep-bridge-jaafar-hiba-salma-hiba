using System;
using System.Linq;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing
{
    /// <summary>
    /// Computes NASCET stenosis percentage using the extracted centerline 
    /// and cross-sectional areas.
    /// NASCET Formula: (1 - (D_stenosis / D_distal)) * 100
    /// </summary>
    public class NascentCalculator
    {
        public StenosisResult Compute(VesselCenterline centerline, double pixelSpacing)
        {
            if (centerline == null || centerline.Nodes.Count == 0)
            {
                return new StenosisResult { Side = centerline?.Side ?? "Unknown", StenosisPercent = 0 };
            }

            // Convert AreaVoxels to physical diameter in mm
            // Area = voxels * spacing^2
            // Area = pi * (D/2)^2 => D = 2 * sqrt(Area / pi)
            var diameters = centerline.Nodes.Select(n => 
                2.0 * Math.Sqrt((n.AreaVoxels * pixelSpacing * pixelSpacing) / Math.PI)
            ).ToList();

            // Smooth the diameters to avoid noise (simple moving average window=3)
            var smoothedDiameters = new double[diameters.Count];
            for (int i = 0; i < diameters.Count; i++)
            {
                double sum = 0;
                int count = 0;
                for (int j = Math.Max(0, i - 1); j <= Math.Min(diameters.Count - 1, i + 1); j++)
                {
                    sum += diameters[j];
                    count++;
                }
                smoothedDiameters[i] = sum / count;
            }

            // D_stenosis is the minimum diameter
            double minDiameter = smoothedDiameters.Min();

            // D_distal (reference diameter) is approximated robustly as the 90th percentile 
            // of the vessel diameter to avoid outliers (e.g. bifurcation widening)
            var sortedDiameters = smoothedDiameters.OrderBy(d => d).ToList();
            int p90Index = (int)(sortedDiameters.Count * 0.90);
            double refDiameter = sortedDiameters[p90Index];

            // Prevent division by zero or negative stenosis
            if (refDiameter <= 0) refDiameter = 1.0; 
            
            double stenosisRatio = minDiameter / refDiameter;
            if (stenosisRatio > 1.0) stenosisRatio = 1.0;

            double stenosisPercent = (1.0 - stenosisRatio) * 100.0;

            return new StenosisResult
            {
                Side = centerline.Side,
                StenosisPercent = stenosisPercent,
                MinimumDiameterMm = minDiameter,
                ReferenceDiameterMm = refDiameter
            };
        }
    }
}
