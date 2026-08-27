using System;
using System.Linq;
using DeepBridge.Core.Models;

namespace DeepBridge.Processing.Quantification
{
    /// <summary>
    /// Calculates ESCT (European Carotid Surgery Trial) stenosis.
    ///
    /// ESCT formula: stenosis% = (1 - D_stenosis / D_reference_original) * 100
    /// where D_reference_original is the estimated original (pre-stenotic) vessel diameter
    /// at the same anatomical level, approximated from the COMMON carotid diameter
    /// (measured distal to the bifurcation, in the healthy portion).
    ///
    /// IMPORTANT LIMITATION:
    /// This implementation can only estimate ESCT when the segmentation mask represents
    /// the LUMEN only (i.e., the blood-filled channel). It CANNOT compute true ESCT
    /// (which requires the outer vessel wall / adventitia diameter) unless the model
    /// provides a dedicated wall-segmentation class.
    ///
    /// When wall segmentation is unavailable, EsctStatus is set to NOT_CALCULABLE.
    /// </summary>
    public class EsctCalculator
    {
        /// <summary>
        /// Minimum number of centerline nodes required to attempt calculation.
        /// </summary>
        private const int MinNodesRequired = 5;

        public StenosisResult3D Calculate(bool[,,] mask, double spacing)
        {
            var result = new StenosisResult3D();

            if (mask == null)
            {
                result.EsctStatus = "NOT_CALCULABLE";
                result.EsctReason = "Mask is null.";
                return result;
            }

            try
            {
                var extractor = new CenterlineExtractor();
                var centerlines = extractor.Extract(mask);

                if (centerlines == null || centerlines.Count == 0)
                {
                    result.EsctStatus = "NOT_CALCULABLE";
                    result.EsctReason = "Centerline extraction returned no results.";
                    return result;
                }

                var mainLine = centerlines.OrderByDescending(c => c.Nodes.Count).First();

                if (mainLine.Nodes.Count < MinNodesRequired)
                {
                    result.EsctStatus = "NOT_CALCULABLE";
                    result.EsctReason = $"Centerline has fewer than {MinNodesRequired} nodes — vessel too short to estimate ESCT.";
                    return result;
                }

                // Collect all per-node lumen cross-sectional areas
                double minArea = double.MaxValue;
                double maxArea = double.MinValue;

                foreach (var node in mainLine.Nodes)
                {
                    if (node.AreaVoxels < minArea) minArea = node.AreaVoxels;
                    if (node.AreaVoxels > maxArea) maxArea = node.AreaVoxels;
                }

                // Convert voxel areas to mm²
                double voxelAreaMm2 = spacing * spacing;
                double minAreaMm2 = minArea * voxelAreaMm2;
                double maxAreaMm2 = maxArea * voxelAreaMm2;

                // Derive equivalent diameters (assuming circular cross-section)
                double dStenosis_mm = 2.0 * Math.Sqrt(minAreaMm2 / Math.PI);
                double dProxy_mm   = 2.0 * Math.Sqrt(maxAreaMm2 / Math.PI);

                if (dProxy_mm <= 0.0 || dStenosis_mm <= 0.0)
                {
                    result.EsctStatus = "NOT_CALCULABLE";
                    result.EsctReason = "Computed lumen diameters are zero or negative — likely invalid mask.";
                    return result;
                }

                // ---------------------------------------------------------------
                // CRITICAL: The ESCT reference diameter is the ORIGINAL vessel
                // outer diameter (including wall + plaque + adventitia), NOT
                // simply the maximum lumen diameter.
                //
                // Without a wall-segmentation class in the ONNX model output,
                // we CANNOT compute true ESCT anatomically.
                //
                // We therefore return NOT_CALCULABLE with a clear explanation,
                // and expose the lumen-derived diameters for informational use
                // only (clearly labelled as LUMEN estimates, not ESCT).
                // ---------------------------------------------------------------
                result.EsctStatus = "NOT_CALCULABLE";
                result.EsctReason = "ESCT requires outer wall / adventitia diameter. " +
                                    "The current segmentation model provides lumen-only data. " +
                                    "True ESCT cannot be computed without a vessel-wall segmentation class. " +
                                    "Lumen diameters are available as informational values only.";

                // Expose lumen estimates as informational-only (NOT clinical ESCT)
                result.EsctLumenMinDiameterMm  = Math.Round(dStenosis_mm, 2);
                result.EsctLumenMaxDiameterMm  = Math.Round(dProxy_mm, 2);

                // EsctPercentage deliberately left at 0 — do not interpolate a clinical value.
                result.EsctPercentage = 0.0;
            }
            catch (Exception ex)
            {
                result.EsctStatus = "NOT_CALCULABLE";
                result.EsctReason = "Exception during ESCT computation: " + ex.Message;
            }

            return result;
        }
    }
}
