namespace DeepBridge.Core.Models
{
    /// <summary>
    /// Métadonnées cliniques associées à un patient pour l'évaluation des risques.
    /// Toutes les propriétés sont nullables lorsque l'information est absente.
    /// </summary>
    public class ClinicalMetadata
    {
        /// <summary>
        /// Âge du patient en années.
        /// </summary>
        public int? Age { get; set; }

        /// <summary>
        /// Sexe du patient.
        /// Valeurs possibles : "M" / "F" / "Unknown".
        /// </summary>
        public string? Sex { get; set; }

        /// <summary>
        /// Indique si le patient a présenté des symptômes d'accident ischémique transitoire (AIT) ou d'accident vasculaire cérébral (AVC).
        /// </summary>
        public bool? Symptomatic { get; set; }

        /// <summary>
        /// Antécédent d'hypertension artérielle (HTA).
        /// </summary>
        public bool? Hypertension { get; set; }

        /// <summary>
        /// Antécédent de diabète sucré.
        /// </summary>
        public bool? Diabetes { get; set; }

        /// <summary>
        /// Statut tabagique actuel ou antérieur (true = fumeur ou ancien fumeur, false = non-fumeur).
        /// </summary>
        public bool? Smoking { get; set; }
    }

    /// <summary>
    /// Recommandations cliniques possibles basées sur l'évaluation.
    /// </summary>
    public enum ClinicalRecommendation
    {
        Surveillance = 0,
        Medical = 1,
        Surgery = 2
    }
}
