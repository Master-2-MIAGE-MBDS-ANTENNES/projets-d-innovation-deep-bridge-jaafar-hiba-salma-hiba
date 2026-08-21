using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DeepBridge.Core.Models
{
    public class DicomVolume
    {
        public string SourceFileName { get; set; } = string.Empty;
        public string PatientID { get; set; }
        public string PatientAge { get; set; }
        public string PatientSex { get; set; }
        public string StudyDate { get; set; }
        public string Modality { get; set; }
        public double RescaleSlope { get; set; }
        public double RescaleIntercept { get; set; }
        public double KVP { get; set; } // Paramètre d'acquisition technique

        // --- GÉOMÉTRIE (Crucial pour la Personne B - Tâche 1.3) ---
        public double PixelSpacing { get; set; }
        public double SliceThickness { get; set; }

        // --- LES DONNÉES BRUTES (Tâche 1.2) ---
        // Matrice 3D réorganisée en : [Profondeur(Z), Hauteur(Y), Largeur(X)]
        public float[,,] VoxelData { get; set; }

        // --- PROPRIÉTÉS DE CONVENANCE (Fixées pour l'ordre Z, Y, X) ---
        // GetLength(0) = Z (Nombre de coupes)
        // GetLength(1) = Y (Rows / Hauteur)
        // GetLength(2) = X (Columns / Largeur)

        public int Depth => VoxelData.GetLength(0);  // Nombre de tranches
        public int Height => VoxelData.GetLength(1); // Nombre de lignes (Y)
        public int Width => VoxelData.GetLength(2);  // Nombre de colonnes (X)
    }
}
