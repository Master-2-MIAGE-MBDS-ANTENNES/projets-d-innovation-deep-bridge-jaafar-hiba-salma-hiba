namespace DeepBridge.Core.Models
{
    /// <summary>
    /// Configuration options for plaque detection.
    /// Allows users/physicians to calibrate the HU thresholds from the UI.
    /// </summary>
    public class PlaqueDetectionOptions
    {
        /// <summary>
        /// Minimum Hounsfield Unit (HU) threshold for calcified plaque detection.
        /// </summary>
        public float MinHU { get; set; } = 130f;

        /// <summary>
        /// Maximum Hounsfield Unit (HU) threshold for calcified plaque detection.
        /// </summary>
        public float MaxHU { get; set; } = 800f;
    }
}
