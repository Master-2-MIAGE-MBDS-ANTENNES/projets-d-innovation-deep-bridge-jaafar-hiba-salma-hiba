using DeepBridge.Core.Models;
using FellowOakDicom;
using FellowOakDicom.Imaging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace DeepBridge.Core.Services
{
    public class DicomLoader
    {
        public (DicomVolume Volume, List<string> Errors) LoadCabinet(string cabFilePath)
        {
            if (!File.Exists(cabFilePath))
                throw new Exception($"Le fichier CAB n'existe pas : {cabFilePath}");

            string extractionDirectory = Path.Combine(
                Path.GetTempPath(),
                "DeepBridge",
                Path.GetFileNameWithoutExtension(cabFilePath) + "_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(extractionDirectory);

            var startInfo = new ProcessStartInfo
            {
                FileName = "expand.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("-F:*");
            startInfo.ArgumentList.Add(cabFilePath);
            startInfo.ArgumentList.Add(extractionDirectory);

            using var process = Process.Start(startInfo)
                ?? throw new Exception("Impossible de démarrer l'extracteur CAB Windows.");
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30 * 60 * 1000))
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // The process may already have exited while the timeout was handled.
                }

                throw new Exception("L'extraction CAB a dépassé 30 minutes et a été arrêtée.");
            }

            if (process.ExitCode != 0)
            {
                string details = errorTask.GetAwaiter().GetResult().Trim();
                throw new Exception($"Échec de l'extraction CAB{(string.IsNullOrWhiteSpace(details) ? "." : $" : {details}")}");
            }

            var result = LoadFullVolume(extractionDirectory);
            result.Volume.SourceFileName = Path.GetFileNameWithoutExtension(cabFilePath);
            result.Errors.Insert(0, $"INFO: Archive CAB extraite automatiquement depuis {Path.GetFileName(cabFilePath)}");
            return result;
        }

        public (DicomVolume Volume, List<string> Errors) LoadFullVolume(string folderPath)
        {
            var errors = new List<string>();

            // VÉRIFICATION : Le dossier existe-t-il ?
            if (!Directory.Exists(folderPath))
                throw new Exception($"Le dossier n'existe pas : {folderPath}");

            // 1. COLLECTE ROBUSTE (Tâche 1.2)
            var rawFiles = Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories);
            errors.Add($"DEBUG: {rawFiles.Length} fichiers trouvés dans le dossier");

            var dicomBag = new ConcurrentBag<DicomFile>();
            int failedCount = 0;

            Parallel.ForEach(rawFiles, f =>
            {
                try
                {
                    var dicomFile = DicomFile.Open(f, FileReadOption.ReadAll);
                    dicomBag.Add(dicomFile);
                }
                catch
                {
                    try
                    {
                        using (var stream = File.OpenRead(f))
                        {
                            var dicomFile = DicomFile.Open(stream);
                            dicomBag.Add(dicomFile);
                        }
                    }
                    catch (Exception ex)
                    {
                        int count = Interlocked.Increment(ref failedCount);
                        if (count <= 1)
                            lock (errors)
                                errors.Add($"DEBUG: Fichier ignoré (non-DICOM): {Path.GetFileName(f)} - {ex.Message}");
                    }
                }
            });

            var dicomList = dicomBag.ToList();

            if (failedCount > 1)
                errors.Add($"DEBUG: ... et {failedCount - 1} autres fichiers non-DICOM ignorés");

            if (!dicomList.Any())
                throw new Exception($"Aucun fichier DICOM valide trouvé dans : {folderPath}");

            errors.Add($"DEBUG: {dicomList.Count} fichiers DICOM chargés");

            // 1.5. FILTRAGE DES FICHIERS NON-IMAGE (SR, Dose Records, etc.)
            int nonImageCount = 0;
            var imageFiles = dicomList.Where(f =>
            {
                var modality = f.Dataset.GetSingleValueOrDefault(DicomTag.Modality, "");
                var sopClass = f.Dataset.GetSingleValueOrDefault(DicomTag.SOPClassUID, "");

                // Exclure les fichiers DICOM non-image
                bool isNonImage = modality == "SR" ||  // Structured Report
                                  modality == "PR" ||  // Presentation State
                                  modality == "KO" ||  // Key Object Selection
                                  modality == "REG" || // Registration
                                  sopClass.Contains("1.2.840.10008.5.1.4.1.1.88");  // Structured Report SOP Classes

                if (isNonImage)
                {
                    nonImageCount++;
                    if (nonImageCount <= 2)
                        errors.Add($"DEBUG: Fichier non-image exclu - Modality: '{modality}'");
                }

                return !isNonImage;
            }).ToList();

            if (nonImageCount > 0)
                errors.Add($"INFO: {nonImageCount} fichier(s) DICOM non-image exclu(s)");

            if (!imageFiles.Any())
                throw new Exception($"Aucun fichier DICOM image trouvé dans : {folderPath}");

            // 2. FILTRAGE OPTIONNEL : Exclure SEULEMENT les scouts/localizers explicites
            var excludedCount = 0;
            var filteredFiles = imageFiles.Where(f =>
            {
                var seriesDesc = f.Dataset.GetSingleValueOrDefault(DicomTag.SeriesDescription, "").ToLower();

                // Protection : vérifier si le tag ImageType existe avant d'y accéder
                var imageTypeArray = f.Dataset.Contains(DicomTag.ImageType)
                    ? f.Dataset.GetValues<string>(DicomTag.ImageType)
                    : new string[0];
                var imageType = string.Join("/", imageTypeArray).ToLower();

                // Exclusion STRICTE : seulement si c'est EXPLICITEMENT un scout/localizer
                bool isScout = seriesDesc.Contains("scout") ||
                               seriesDesc.Contains("localizer") ||
                               seriesDesc.Contains("topogram") ||
                               imageType.Contains("localizer");

                if (isScout)
                {
                    excludedCount++;
                    if (excludedCount <= 2)
                    {
                        errors.Add($"DEBUG: Coupe exclue - SeriesDesc: '{seriesDesc}', ImageType: '{imageType}'");
                    }
                }

                return !isScout;
            }).ToList();

            if (excludedCount > 0)
                errors.Add($"INFO: {excludedCount} coupe(s) de localisation exclue(s)");

            // On utilise les fichiers filtrés pour la suite
            var targetFiles = filteredFiles.Any() ? filteredFiles : dicomList;

            // 2.5. REGROUPEMENT PAR SÉRIE (pour éviter de mélanger plusieurs acquisitions)
            var seriesGroups = targetFiles.GroupBy(f => 
                f.Dataset.GetSingleValueOrDefault(DicomTag.SeriesInstanceUID, "unknown"))
                .ToList();

            if (seriesGroups.Count > 1)
            {
                errors.Add($"INFO: {seriesGroups.Count} séries différentes détectées dans le dossier");

                // On prend la série avec le PLUS de coupes (probablement la série principale)
                var mainSeries = seriesGroups.OrderByDescending(g => g.Count()).First();
                errors.Add($"INFO: Série principale sélectionnée avec {mainSeries.Count()} coupes");

                targetFiles = mainSeries.ToList();
            }

            // 3. TRI PAR POSITION PHYSIQUE (Axe Z)
            var sortedFiles = targetFiles
                .OrderBy(f => f.Dataset.GetValues<double>(DicomTag.ImagePositionPatient)[2])
                .ToList();

            // 4. CALCUL DE LA GÉOMÉTRIE RÉELLE (Tâche 1.3)
            var firstDs = sortedFiles[0].Dataset;
            double nominalThickness = firstDs.GetSingleValueOrDefault(DicomTag.SliceThickness, 0.0);
            var pixelSpacing = firstDs.GetValues<double>(DicomTag.PixelSpacing);

            // Calcul de l'écart moyen (Z-Spacing) entre les premières tranches
            double averageGap = nominalThickness;
            if (sortedFiles.Count > 1)
            {
                var gaps = new List<double>();
                for (int i = 0; i < Math.Min(sortedFiles.Count - 1, 10); i++)
                {
                    double z1 = sortedFiles[i].Dataset.GetValues<double>(DicomTag.ImagePositionPatient)[2];
                    double z2 = sortedFiles[i + 1].Dataset.GetValues<double>(DicomTag.ImagePositionPatient)[2];
                    gaps.Add(Math.Abs(z2 - z1));
                }
                averageGap = gaps.Average();
            }

            errors.Add($"INFO: Espacement moyen détecté : {averageGap:F2} mm");

            // 5. CONTRÔLE QUALITÉ DES TROUS (QA)
            int holes = 0;
            double tolerance = averageGap * 1.5; // Alerte si un saut fait plus de 1.5x l'écart moyen
            for (int i = 0; i < sortedFiles.Count - 1; i++)
            {
                double z1 = sortedFiles[i].Dataset.GetValues<double>(DicomTag.ImagePositionPatient)[2];
                double z2 = sortedFiles[i + 1].Dataset.GetValues<double>(DicomTag.ImagePositionPatient)[2];
                double gap = Math.Abs(z2 - z1);

                if (gap > tolerance)
                {
                    holes++;
                    errors.Add($"⚠️ TROU DETECTÉ entre Z={z1:F2} et Z={z2:F2} (Ecart: {gap:F2}mm)");
                }
            }

            // 6. INITIALISATION DU VOLUME 3D
            int rows = firstDs.GetSingleValue<int>(DicomTag.Rows);
            int cols = firstDs.GetSingleValue<int>(DicomTag.Columns);
            int slices = sortedFiles.Count;

            var volume = new DicomVolume
            {
                SourceFileName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                PatientID = firstDs.GetSingleValueOrDefault(DicomTag.PatientID, "Inconnu"),
                PatientAge = firstDs.GetSingleValueOrDefault(DicomTag.PatientAge, "N/A"),
                PatientSex = firstDs.GetSingleValueOrDefault(DicomTag.PatientSex, "N/A"),
                Modality = firstDs.GetSingleValueOrDefault(DicomTag.Modality, "CT"),
                StudyDate = firstDs.GetSingleValueOrDefault(DicomTag.StudyDate, "N/A"),
                KVP = firstDs.GetSingleValueOrDefault(DicomTag.KVP, 0.0),
                PixelSpacing = pixelSpacing[0],
                RescaleSlope = firstDs.GetSingleValueOrDefault(DicomTag.RescaleSlope, 1.0),
                RescaleIntercept = firstDs.GetSingleValueOrDefault(DicomTag.RescaleIntercept, 0.0),

                // CRUCIAL (Tâche 1.3) : On transmet l'espacement RÉEL (ex: 5.62) et non le nominal (3.0)
                SliceThickness = averageGap,

                VoxelData = new float[slices, rows, cols]
            };

            // 7. REMPLISSAGE PARALLÈLE (Calcul HU)
            Parallel.For(0, slices, z =>
            {
                var ds = sortedFiles[z].Dataset;
                var pixelData = DicomPixelData.Create(ds);
                var buffer = pixelData.GetFrame(0);

                // Conversion byte[] vers short[]
                short[] rawPixels = new short[buffer.Size / 2];
                Buffer.BlockCopy(buffer.Data, 0, rawPixels, 0, (int)buffer.Size);

                double slope = ds.GetSingleValueOrDefault(DicomTag.RescaleSlope, 1.0);
                double intercept = ds.GetSingleValueOrDefault(DicomTag.RescaleIntercept, 0.0);

                for (int i = 0; i < rawPixels.Length; i++)
                {
                    int x = i % cols;
                    int y = i / cols;
                    volume.VoxelData[z, y, x] = (float)(rawPixels[i] * slope + intercept);
                }
            });

            return (volume, errors);
        }
    }
}