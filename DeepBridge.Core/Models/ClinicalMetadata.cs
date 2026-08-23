using System;

namespace DeepBridge.Core.Models
{
    public enum ClinicalRecommendation
    {
        Surveillance = 0,
        Medical = 1,
        Surgery = 2
    }

    public class ClinicalMetadata
    {
        public int Age { get; set; }
        public string Sex { get; set; } = "M";
        public bool IsSymptomatic { get; set; }
        public bool Symptomatic
        {
            get => IsSymptomatic;
            set => IsSymptomatic = value;
        }
        public bool Hypertension { get; set; }
        public bool Diabetes { get; set; }
        public bool Smoking { get; set; }
        public string CalculatedRiskScore { get; set; } = "Low";
    }
}
