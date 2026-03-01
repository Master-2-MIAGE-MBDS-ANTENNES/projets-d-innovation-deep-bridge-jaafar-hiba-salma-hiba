using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DeepBridge.Core.Models
{
    public class ScanReport
    {
        // --- Métadonnées (Tâche 1.4) ---
        public string PatientID { get; set; }
        public string PatientAge { get; set; }
        public string PatientSex { get; set; }
        public string Modality { get; set; }
        public double KVP { get; set; }
        public double RescaleSlope { get; set; }
        public double RescaleIntercept { get; set; }
        public DateTime AnalysisDate { get; set; }
        public int TotalSlices { get; set; }
       
        public double PixelSpacing { get; set; }
        public double SliceThickness { get; set; } // Ici, on stockera l'espacement réel (5.62)
        public double NominalThickness { get; set; } // L'épaisseur déclarée (3.00)

        // --- Qualité Physique (Tâche 1.5) ---
        public bool IsComplete { get; set; }      // true si aucun trou dans le Z-gap
        public bool SpacingConsistent { get; set; } // true si PixelSpacing est constant

        // --- Statistiques Hounsfield (MathNet) ---
        public float AverageHU { get; set; }
        public float StandardDeviationHU { get; set; }

        // --- Logs et Statut ---
        public List<string> Errors { get; set; } = new List<string>();   // Bloquant (ex: Modality != CT)
        public List<string> Warnings { get; set; } = new List<string>(); // Info (ex: Bruit élevé)

        // Résumé pour le CSV : si on a des erreurs, le statut est "Problème"
        public string Status => Errors.Any() ? "Problème" : "OK";
    }
}
