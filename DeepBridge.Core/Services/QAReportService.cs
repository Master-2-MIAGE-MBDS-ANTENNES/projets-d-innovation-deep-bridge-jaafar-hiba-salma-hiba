using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json; // Assure-toi d'avoir le package Newtonsoft.Json
using DeepBridge.Core.Models;

namespace DeepBridge.Core.Services
{
    public class QAReportService
    {
        /// <summary>
        /// Génère le rapport complet, sauvegarde le JSON et met à jour le CSV global.
        /// </summary>
        public void GenerateAndSave(DicomVolume volume, List<string> loaderErrors, string folderPath)
        {
            // 1. Création de l'objet de rapport (Tâche 1.4 & 1.5)
            var report = new ScanReport
            {
                PatientID = volume.PatientID,
                PatientAge = volume.PatientAge,
                RescaleSlope = volume.RescaleSlope,
                RescaleIntercept = volume.RescaleIntercept,

                PixelSpacing = volume.PixelSpacing,
                SliceThickness = volume.SliceThickness,
                PatientSex = volume.PatientSex,
                KVP = volume.KVP,
                TotalSlices = volume.Depth,
                AnalysisDate = DateTime.Now,
                Errors = loaderErrors,
                IsComplete = !loaderErrors.Any(e => e.Contains("manquante")),
                SpacingConsistent = !loaderErrors.Any(e => e.Contains("Spacing"))
            };

            // Calcul de stats rapides (HU)
            CalculateVolumeStats(volume, report);

            // 2. Sauvegarde du JSON individuel (Tâche 1.4)
            string jsonPath = Path.Combine(folderPath, "qa_report.json");
            string jsonContent = JsonConvert.SerializeObject(report, Formatting.Indented);
            File.WriteAllText(jsonPath, jsonContent);

            // 3. Mise à jour du CSV Global (Tâche 1.5)
            // On le place souvent un dossier au-dessus ou à la racine du projet
            string globalCsvPath = Path.Combine(Directory.GetParent(folderPath).FullName, "global_status_report.csv");
            AppendToGlobalCSV(report, globalCsvPath);
        }

        private void CalculateVolumeStats(DicomVolume volume, ScanReport report)
        {
            // Petit échantillonnage pour ne pas ralentir l'appli
            float sum = 0;
            int count = 0;
            // On regarde juste quelques points au centre du volume
            for (int z = 0; z < volume.Depth; z += 5)
            {
                sum += volume.VoxelData[z, volume.Height / 2, volume.Width / 2];
                count++;
            }
            report.AverageHU = sum / count;
        }

        private void AppendToGlobalCSV(ScanReport report, string csvPath)
        {
            // Si le fichier n'existe pas, on crée l'en-tête
            if (!File.Exists(csvPath))
            {
                string header = "Date;PatientID;TotalSlices;Status;Errors";
                File.WriteAllText(csvPath, header + Environment.NewLine);
            }

            // On nettoie la liste d'erreurs pour qu'elle tienne sur une seule cellule CSV (on remplace les ; par ,)
            string allErrors = string.Join(" | ", report.Errors).Replace(";", ",");

            string line = $"{report.AnalysisDate:yyyy-MM-dd HH:mm};" +
                          $"{report.PatientID};" +
                          $"{report.TotalSlices};" +
                          $"{report.Status};" +
                          $"{allErrors}";

            File.AppendAllLines(csvPath, new[] { line });
        }
    }
}