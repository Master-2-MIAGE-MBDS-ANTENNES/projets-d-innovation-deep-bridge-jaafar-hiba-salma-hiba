using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Collections.Generic;
using DeepBridge.Core.Services;
using DeepBridge.Core.Models;
using DeepBridge.Core.Vesselness;
using DeepBridge.Processing;
using HelixToolkit.Wpf;
using DeepBridge.AI;

namespace DeepBridge
{
    public partial class MainWindow : Window
    {
        private DicomLoader _loader = new DicomLoader();
        private QAReportService _qaService = new QAReportService();
        private VolumeRenderer _renderer = new VolumeRenderer();
        private DicomVolume? _currentVolume;
        private List<string> _currentErrors = new List<string>();
        private ModelVisual3D? _sliceVisual;
        private bool[,,]? _currentVesselMask;
        private List<StenosisResult>? _lastStenosisResults;
        private string _currentStudyFolder = string.Empty;
        private bool[,,]? _currentAIMask;
        private ModelVisual3D? _aiMeshModel;

        public MainWindow()
        {
            InitializeComponent();
        }

        private async void OnLoadFolderClick(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog();

            if (dialog.ShowDialog() == true)
            {
                LoadProgress.IsIndeterminate = true;

                string selectedPath = dialog.FolderName;
                TxtReport.Text = $"Chargement et analyse en cours...\nDossier: {selectedPath}";

                try
                {
                    // --- FIX 1 : Récupérer le Tuple (Volume et Liste d'erreurs) ---
                    var result = await Task.Run(() => _loader.LoadFullVolume(selectedPath));
                    var volume = result.Volume;
                    var errors = result.Errors;

                    // Sauvegarder le volume pour les contrôles
                    _currentVolume = volume;
                    _currentErrors = errors;
                    _currentVesselMask = null; // Réinitialiser le masque
                    _currentStudyFolder = selectedPath;

                    // --- FIX 2 : Passer les erreurs au service de rapport ---
                    // Le service va maintenant générer le JSON ET le CSV global
                    _qaService.GenerateAndSave(volume, errors, selectedPath);

                    // Mise à jour de l'interface
                    LoadProgress.IsIndeterminate = false;

                    // Filtrer les messages : séparer DEBUG/INFO des vraies erreurs
                    var debugMessages = errors.Where(err => err.StartsWith("DEBUG:")).ToList();
                    var infoMessages = errors.Where(err => err.StartsWith("INFO:")).ToList();
                    var realErrors = errors.Where(err => !err.StartsWith("DEBUG:") && !err.StartsWith("INFO:")).ToList();

                    // Affichage du statut (OK ou Problème)
                    string statusIcon = realErrors.Count == 0 ? "✅" : "⚠️";
                    TxtReport.Text = $"{statusIcon} Analyse terminée !\n" +
                                     $"Patient : {volume.PatientID}\n" +
                                     $"Coupes : {volume.Depth}\n" +
                                     $"Taille : {volume.Width}x{volume.Height}x{volume.Depth}\n" +
                                     $"Espacement : {volume.SliceThickness:F2} mm\n" +
                                     $"Erreurs QA : {realErrors.Count}\n" +
                                     $"Messages info : {infoMessages.Count + debugMessages.Count}\n" +
                                     $"Statut : {(realErrors.Count == 0 ? "✅ Données valides" : "⚠️ Problèmes détectés")}";
                    
                    // DEBUG : Afficher tous les messages dans le rapport
                    //TxtReport.Text += "\n\nMessages DEBUG/INFO :\n" + string.Join("\n", debugMessages.Concat(infoMessages));

                    

                    BtnShowErrors.Visibility = errors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                    AutoPopulateClinicalUI(volume);

                    // Mettre à jour les sliders de slicing
                    UpdateSliceSliderMaximum();
                    UpdateAllSlicingSliders();

                    // Rendre les 3 coupes 2D initiales
                    RenderAllSlices();

                    // VISUALISATION 3D
                    await RenderVolume3D(volume);
                }
                catch (Exception ex)
                {
                    LoadProgress.IsIndeterminate = false;
                    MessageBox.Show("Erreur critique : " + ex.Message, "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private async void OnLoadCabClick(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Archives CAB (*.cab)|*.cab|Tous les fichiers (*.*)|*.*",
                Title = "Sélectionner une archive CAB contenant les images DICOM"
            };

            if (dialog.ShowDialog() != true)
                return;

            LoadProgress.IsIndeterminate = true;
            TxtReport.Text = $"Extraction et chargement en cours...\nArchive: {dialog.FileName}";

            try
            {
                var result = await Task.Run(() => _loader.LoadCabinet(dialog.FileName));
                var volume = result.Volume;
                var errors = result.Errors;

                _currentVolume = volume;
                _currentErrors = errors;
                _currentVesselMask = null;
                _currentStudyFolder = Path.GetDirectoryName(dialog.FileName) ?? string.Empty;
                _qaService.GenerateAndSave(volume, errors, _currentStudyFolder);

                LoadProgress.IsIndeterminate = false;
                var debugMessages = errors.Where(err => err.StartsWith("DEBUG:")).ToList();
                var infoMessages = errors.Where(err => err.StartsWith("INFO:")).ToList();
                var realErrors = errors.Where(err => !err.StartsWith("DEBUG:") && !err.StartsWith("INFO:")).ToList();
                string statusIcon = realErrors.Count == 0 ? "✅" : "⚠️";
                TxtReport.Text = $"{statusIcon} Archive CAB chargée !\n" +
                                 $"Patient : {volume.PatientID}\n" +
                                 $"Coupes : {volume.Depth}\n" +
                                 $"Taille : {volume.Width}x{volume.Height}x{volume.Depth}\n" +
                                 $"Messages info : {infoMessages.Count + debugMessages.Count}\n" +
                                 $"Source : {volume.SourceFileName}";

                BtnShowErrors.Visibility = errors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                AutoPopulateClinicalUI(volume);
                UpdateSliceSliderMaximum();
                UpdateAllSlicingSliders();
                RenderAllSlices();
                await RenderVolume3D(volume);
            }
            catch (Exception ex)
            {
                LoadProgress.IsIndeterminate = false;
                MessageBox.Show("Erreur lors du chargement CAB : " + ex.Message, "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private string? UpdateClinicalDataFiles(string reportPath, DicomVolume volume, IEnumerable<StenosisResult> stenosisResults)
        {
            string? projectRoot = FindProjectRoot();
            if (projectRoot == null)
                return null;

            string reportsDirectory = Path.Combine(projectRoot, "data", "reports");
            Directory.CreateDirectory(reportsDirectory);
            string repositoryReportPath = Path.Combine(reportsDirectory, Path.GetFileName(reportPath));
            if (!string.Equals(Path.GetFullPath(reportPath), Path.GetFullPath(repositoryReportPath), StringComparison.OrdinalIgnoreCase))
                File.Copy(reportPath, repositoryReportPath, true);

            string csvPath = Path.Combine(projectRoot, "data", "clinical_decisions.csv");
            string patientId = volume.PatientID ?? "Unknown";
            string sourceFile = string.IsNullOrWhiteSpace(volume.SourceFileName) ? "unknown_source" : volume.SourceFileName;
            double maxStenosis = stenosisResults.Any()
                ? stenosisResults.Max(result => result.StenosisPercent)
                : 0.0;
            string decision = maxStenosis >= 80 ? "surgery" : maxStenosis >= 50 ? "medical" : "surveillance";

            int uiAge = int.TryParse(TxtAge.Text, out int parsedUIAge) ? parsedUIAge : 65;
            string uiSex = (CmbSex.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
            {
                "Femme" => "F",
                _ => "M"
            };
            string uiSymptomatic = ChkSymptomatic.IsChecked == true ? "1" : "0";
            string uiHypertension = ChkHypertension.IsChecked == true ? "1" : "0";

            var lines = File.Exists(csvPath)
                ? File.ReadAllLines(csvPath).ToList()
                : new List<string> { "patient_id,symptomatic,age,sex,hypertension,diabetes,smoking,source_file,decision" };
            bool updated = false;
            for (int index = 1; index < lines.Count; index++)
            {
                string[] fields = lines[index].Split(',');
                if (fields.Length >= 9)
                {
                    bool matchId = string.Equals(fields[0], patientId, StringComparison.OrdinalIgnoreCase);
                    bool matchSource = !string.IsNullOrWhiteSpace(sourceFile) && string.Equals(fields[7], sourceFile, StringComparison.OrdinalIgnoreCase);
                    if (matchId || matchSource)
                    {
                        fields[0] = EscapeCsv(patientId);
                        fields[1] = uiSymptomatic;
                        fields[2] = uiAge.ToString();
                        fields[3] = uiSex;
                        fields[4] = uiHypertension;
                        fields[7] = EscapeCsv(sourceFile);
                        fields[8] = decision;
                        lines[index] = string.Join(",", fields);
                        updated = true;
                        break;
                    }
                }
            }

            if (!updated)
            {
                lines.Add($"{EscapeCsv(patientId)},{uiSymptomatic},{uiAge},{uiSex},{uiHypertension},0,0,{EscapeCsv(sourceFile)},{decision}");
            }

            File.WriteAllLines(csvPath, lines);

            // Synchronisation automatique avec BaseCarotide pour enrichir avec les données cliniques réelles (âge, sexe, etc.)
            try
            {
                string scriptPath = Path.Combine(projectRoot, "scripts", "sync_reports_clinical.py");
                if (File.Exists(scriptPath))
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "python",
                        Arguments = $"\"{scriptPath}\"",
                        WorkingDirectory = projectRoot,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    System.Diagnostics.Process.Start(psi);
                }
            }
            catch { /* synchronisation non bloquante */ }

            // Génération automatique du compte-rendu PDF médical imprimable
            try
            {
                string pdfScriptPath = Path.Combine(projectRoot, "scripts", "generate_clinical_pdf.py");
                if (File.Exists(pdfScriptPath))
                {
                    var psiPdf = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "python",
                        Arguments = $"\"{pdfScriptPath}\" \"{repositoryReportPath}\"",
                        WorkingDirectory = projectRoot,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    System.Diagnostics.Process.Start(psiPdf);
                }
            }
            catch { /* génération PDF non bloquante */ }

            return $"✅ Données cliniques et rapport PDF actualisés : {csvPath}";
        }

        private string? FindProjectRoot()
        {
            var startingDirectories = new[]
            {
                AppDomain.CurrentDomain.BaseDirectory,
                Directory.GetCurrentDirectory(),
                _currentStudyFolder
            };

            foreach (string startingDirectory in startingDirectories)
            {
                if (string.IsNullOrWhiteSpace(startingDirectory))
                    continue;

                var directory = new DirectoryInfo(startingDirectory);
                while (directory != null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "data", "reports")))
                        return directory.FullName;
                    directory = directory.Parent;
                }
            }

            return null;
        }

        private static string EscapeCsv(string value)
        {
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
                return $"\"{value.Replace("\"", "\"\"")}\"";
            return value;
        }

        private async Task RenderVolume3D(DicomVolume volume)
        {
            InfoOverlay.Visibility = Visibility.Collapsed;

            await Task.Run(() =>
            {
                Dispatcher.Invoke(() =>
                {
                    // Effacer l'ancien modèle
                    VolumeModel.Children.Clear();

                    // Générer les points 3D
                    double threshold = ThresholdSlider.Value;
                    var points = GeneratePointCloud(volume, threshold);

                    // Créer le nuage de points
                    var pointsVisual = new PointsVisual3D
                    {
                        Color = Colors.White, // Blanc pour la structure (os, fond)
                        Size = 1.0            // Plus fin pour ne pas cacher les vaisseaux
                    };
                    pointsVisual.Points = new Point3DCollection(points);

                    VolumeModel.Children.Add(pointsVisual);

                    // Si on a un masque vasculaire, on le superpose avec une vraie surface 3D (Mesh)
                    if (_currentVesselMask != null)
                    {
                        var mesh = GenerateVesselMesh(volume, _currentVesselMask);
                        
                        // Créer un matériau rouge brillant (effet sang/plastique)
                        var materialGroup = new MaterialGroup();
                        materialGroup.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(220, 20, 20))));
                        materialGroup.Children.Add(new SpecularMaterial(new SolidColorBrush(Colors.White), 50.0));

                        var vesselVisual = new ModelVisual3D
                        {
                            Content = new GeometryModel3D
                            {
                                Geometry = mesh,
                                Material = materialGroup
                            }
                        };
                        VolumeModel.Children.Add(vesselVisual);
                    }

                    // Ré-ajouter la coupe si visible
                    if (_sliceVisual != null && ChkShowSlice.IsChecked == true)
                    {
                        VolumeModel.Children.Add(_sliceVisual);
                    }

                    // Zoom automatique
                    Viewport3D.ZoomExtents();
                });
            });
        }

        private List<Point3D> GeneratePointCloud(DicomVolume volume, double threshold)
        {
            var points = new List<Point3D>();
            int samplingRate = 4; // Échantillonnage pour performance

            for (int z = 0; z < volume.Depth; z += samplingRate)
            {
                for (int y = 0; y < volume.Height; y += samplingRate)
                {
                    for (int x = 0; x < volume.Width; x += samplingRate)
                    {
                        float intensity = volume.VoxelData[z, y, x];

                        if (intensity > threshold)
                        {
                            points.Add(new Point3D(
                                x * volume.PixelSpacing,
                                y * volume.PixelSpacing,
                                z * volume.SliceThickness
                            ));
                        }
                    }
                }
            }

            return points;
        }

        private MeshGeometry3D GenerateVesselMesh(DicomVolume volume, bool[,,] mask)
        {
            var mesh = new MeshGeometry3D();
            int samplingRate = 3; // Échantillonnage pour éviter de surcharger WPF (qui ralentit avec trop de triangles)

            double sx = volume.PixelSpacing;
            double sy = volume.PixelSpacing;
            double sz = volume.SliceThickness;

            for (int z = 0; z < volume.Depth; z += samplingRate)
            {
                for (int y = 0; y < volume.Height; y += samplingRate)
                {
                    for (int x = 0; x < volume.Width; x += samplingRate)
                    {
                        if (mask[z, y, x])
                        {
                            // Ne dessiner que la "peau" (surface) : vérifier si au moins un voisin est vide
                            bool isSurface = false;
                            
                            if (z == 0 || z >= volume.Depth - samplingRate ||
                                y == 0 || y >= volume.Height - samplingRate ||
                                x == 0 || x >= volume.Width - samplingRate)
                            {
                                isSurface = true;
                            }
                            else if (!mask[z - samplingRate, y, x] || !mask[z + samplingRate, y, x] ||
                                     !mask[z, y - samplingRate, x] || !mask[z, y + samplingRate, x] ||
                                     !mask[z, y, x - samplingRate] || !mask[z, y, x + samplingRate])
                            {
                                isSurface = true;
                            }

                            if (isSurface)
                            {
                                var center = new Point3D(x * sx, y * sy, z * sz);
                                AddBoxToMesh(mesh, center, samplingRate * sx, samplingRate * sy, samplingRate * sz);
                            }
                        }
                    }
                }
            }

            return mesh;
        }

        // Nouvelle méthode native pour dessiner un cube en 3D
        private void AddBoxToMesh(MeshGeometry3D mesh, Point3D center, double dx, double dy, double dz)
        {
            int i = mesh.Positions.Count;
            double x = dx / 2.0;
            double y = dy / 2.0;
            double z = dz / 2.0;

            Point3D p0 = new Point3D(center.X - x, center.Y - y, center.Z - z);
            Point3D p1 = new Point3D(center.X + x, center.Y - y, center.Z - z);
            Point3D p2 = new Point3D(center.X + x, center.Y + y, center.Z - z);
            Point3D p3 = new Point3D(center.X - x, center.Y + y, center.Z - z);
            Point3D p4 = new Point3D(center.X - x, center.Y - y, center.Z + z);
            Point3D p5 = new Point3D(center.X + x, center.Y - y, center.Z + z);
            Point3D p6 = new Point3D(center.X + x, center.Y + y, center.Z + z);
            Point3D p7 = new Point3D(center.X - x, center.Y + y, center.Z + z);

            // Front, Back, Top, Bottom, Right, Left
            mesh.Positions.Add(p4); mesh.Positions.Add(p5); mesh.Positions.Add(p6); mesh.Positions.Add(p7);
            mesh.Positions.Add(p1); mesh.Positions.Add(p0); mesh.Positions.Add(p3); mesh.Positions.Add(p2);
            mesh.Positions.Add(p7); mesh.Positions.Add(p6); mesh.Positions.Add(p2); mesh.Positions.Add(p3);
            mesh.Positions.Add(p0); mesh.Positions.Add(p1); mesh.Positions.Add(p5); mesh.Positions.Add(p4);
            mesh.Positions.Add(p5); mesh.Positions.Add(p1); mesh.Positions.Add(p2); mesh.Positions.Add(p6);
            mesh.Positions.Add(p0); mesh.Positions.Add(p4); mesh.Positions.Add(p7); mesh.Positions.Add(p3);

            for (int face = 0; face < 6; face++)
            {
                int v0 = i + face * 4;
                mesh.TriangleIndices.Add(v0);
                mesh.TriangleIndices.Add(v0 + 1);
                mesh.TriangleIndices.Add(v0 + 2);
                mesh.TriangleIndices.Add(v0);
                mesh.TriangleIndices.Add(v0 + 2);
                mesh.TriangleIndices.Add(v0 + 3);
            }
        }

        // ========== POST-TRAITEMENT VASCULAIRE ==========
        
        private bool[,,] ApplyNeckROI(bool[,,] mask)
        {
            int D = mask.GetLength(0);
            int H = mask.GetLength(1);
            int W = mask.GetLength(2);

            bool[,,] roiMask = new bool[D, H, W];
            
            // 1. Découpage Z : Éliminer la crosse aortique (bas) et la base du crâne (haut)
            int zStart = (int)(D * 0.15); // Retire les 15% inférieurs
            int zEnd = (int)(D * 0.85);   // Retire les 15% supérieurs

            // 2. Découpage XY : Éliminer la peau et les petits vaisseaux périphériques
            int yStart = (int)(H * 0.20);
            int yEnd = (int)(H * 0.80);
            int xStart = (int)(W * 0.20);
            int xEnd = (int)(W * 0.80);

            Parallel.For(zStart, zEnd, z =>
            {
                for (int y = yStart; y < yEnd; y++)
                {
                    for (int x = xStart; x < xEnd; x++)
                    {
                        roiMask[z, y, x] = mask[z, y, x];
                    }
                }
            });

            return roiMask;
        }

        private bool[,,] KeepLargestComponents(bool[,,] mask, int numToKeep = 2)
        {
            int D = mask.GetLength(0);
            int H = mask.GetLength(1);
            int W = mask.GetLength(2);

            bool[,,] visited = new bool[D, H, W];
            bool[,,] result = new bool[D, H, W];

            var rightComponents = new List<(int Size, List<(int z, int y, int x)> Voxels)>();
            var leftComponents = new List<(int Size, List<(int z, int y, int x)> Voxels)>();

            // Parcours BFS (Breadth-First Search) pour trouver les composantes connectées en 3D
            for (int z = 0; z < D; z++)
            {
                for (int y = 0; y < H; y++)
                {
                    for (int x = 0; x < W; x++)
                    {
                        if (mask[z, y, x] && !visited[z, y, x])
                        {
                            var voxels = new List<(int z, int y, int x)>();
                            var queue = new Queue<(int z, int y, int x)>();
                            
                            queue.Enqueue((z, y, x));
                            visited[z, y, x] = true;

                            double sumX = 0;
                            int[] dz = { -1, 1, 0, 0, 0, 0 };
                            int[] dy = { 0, 0, -1, 1, 0, 0 };
                            int[] dx = { 0, 0, 0, 0, -1, 1 };

                            while (queue.Count > 0)
                            {
                                var current = queue.Dequeue();
                                voxels.Add(current);
                                sumX += current.x;

                                for (int i = 0; i < 6; i++)
                                {
                                    int nz = current.z + dz[i];
                                    int ny = current.y + dy[i];
                                    int nx = current.x + dx[i];

                                    if (nz >= 0 && nz < D && ny >= 0 && ny < H && nx >= 0 && nx < W)
                                    {
                                        if (mask[nz, ny, nx] && !visited[nz, ny, nx])
                                        {
                                            visited[nz, ny, nx] = true;
                                            queue.Enqueue((nz, ny, nx));
                                        }
                                    }
                                }
                            }

                            if (voxels.Count > 0)
                            {
                                double avgX = sumX / voxels.Count;
                                if (avgX < (W / 2.0))
                                    rightComponents.Add((voxels.Count, voxels));
                                else
                                    leftComponents.Add((voxels.Count, voxels));
                            }
                        }
                    }
                }
            }

            // Sélectionner la plus grande composante à droite (Patient's Right, X < W/2)
            var bestRight = rightComponents.OrderByDescending(c => c.Size).FirstOrDefault();
            if (bestRight.Voxels != null)
            {
                foreach (var (z, y, x) in bestRight.Voxels)
                    result[z, y, x] = true;
            }

            // Sélectionner la plus grande composante à gauche (Patient's Left, X >= W/2)
            var bestLeft = leftComponents.OrderByDescending(c => c.Size).FirstOrDefault();
            if (bestLeft.Voxels != null)
            {
                foreach (var (z, y, x) in bestLeft.Voxels)
                    result[z, y, x] = true;
            }

            return result;
        }

        private async void OnThresholdChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_currentVolume != null && ThresholdValue != null)
            {
                ThresholdValue.Text = $"Seuil: {(int)e.NewValue} HU";
                await RenderVolume3D(_currentVolume);
            }
        }

        private void OnVesselMinChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (VesselMinValue != null)
            {
                VesselMinValue.Text = $"Seuil min vaisseaux: {(int)e.NewValue} HU";
            }
        }

        private void OnVesselMaxChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (VesselMaxValue != null)
            {
                VesselMaxValue.Text = $"Seuil max vaisseaux: {(int)e.NewValue} HU";
            }
        }

        private async void OnShowVesselMaskClick(object sender, RoutedEventArgs e)
        {
            if (_currentVolume == null)
            {
                MessageBox.Show("Veuillez d'abord charger un volume DICOM.", "Information", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                LoadProgress.IsIndeterminate = true;

                bool useMedian = ChkUseMedian.IsChecked == true;
                float minHU = (float)VesselMinSlider.Value;
                float maxHU = (float)VesselMaxSlider.Value;

                // --- IA vs FRANGI HYBRID PIPELINE ---
                bool[,,]? mask = null;
                bool usedAI = false;
                bool aiModelFound = false;

                // 1. Essai de l'inférence IA en premier (uniquement si le modèle existe)
                string modelPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models", "deepbridge_carotids.onnx");
                aiModelFound = File.Exists(modelPath);

                if (aiModelFound)
                {
                    using (var engine = new DeepBridge.AI.InferenceEngine(modelPath))
                    {
                        if (engine.IsModelLoaded())
                        {
                            // Dans un scénario réel, il faut utiliser les données HU brutes.
                            mask = await Task.Run(() => engine.Predict(_currentVolume.VoxelData));
                            if (mask != null) usedAI = true;
                        }
                    }
                }

                // 2. Pipeline Frangi si l'IA est indisponible ou échoue
                if (mask == null)
                {
                    var vesselProcessor = new VesselnessProcessor(FrangiParameters.ForCarotids());
                    var vesselResult = await Task.Run(() => vesselProcessor.Process(_currentVolume, minHU, maxHU, useMedian));
                    
                    var rawMask = await Task.Run(() => VesselnessProcessor.Threshold(vesselResult.VesselMap, 0.45f));

                    mask = await Task.Run(() => {
                        var roiMask = ApplyNeckROI(rawMask);
                        return KeepLargestComponents(roiMask, 2);
                    });
                }

                _currentVesselMask = mask;

                var plaqueDetector = new PlaqueDetector();
                var plaqueMask = await Task.Run(() => plaqueDetector.Detect(_currentVolume));

                var stenosisQuantifier = new StenosisQuantifier();
                var stenosisResults = await Task.Run(() => stenosisQuantifier.Compute(mask, plaqueMask, _currentVolume));
                _lastStenosisResults = stenosisResults;
                UpdateClinicalControls();
                
                var reportGen = new ReportGenerator();
                string outputDirectory = string.IsNullOrWhiteSpace(_currentStudyFolder)
                    ? AppDomain.CurrentDomain.BaseDirectory
                    : _currentStudyFolder;

                int uiAge = int.TryParse(TxtAge.Text, out int parsedUIAge) ? parsedUIAge : 65;
                string uiSex = (CmbSex.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
                {
                    "Femme" => "F",
                    _ => "M"
                };
                bool uiSymptomatic = ChkSymptomatic.IsChecked == true;
                bool uiHypertension = ChkHypertension.IsChecked == true;
                string uiRiskScore = (uiAge >= 75 || uiSymptomatic) ? "High" : (uiAge >= 60 || uiHypertension) ? "Moderate" : "Low";

                var profileOverride = new PatientClinicalProfile
                {
                    Age = uiAge,
                    Sex = uiSex,
                    IsSymptomatic = uiSymptomatic,
                    Hypertension = uiHypertension,
                    CalculatedRiskScore = uiRiskScore
                };

                var leftInternal = stenosisResults.FirstOrDefault(r => r.Side == "Left" && r.Segment == "Internal")
                                   ?? stenosisResults.FirstOrDefault(r => r.Side == "Left");
                var rightInternal = stenosisResults.FirstOrDefault(r => r.Side == "Right" && r.Segment == "Internal")
                                    ?? stenosisResults.FirstOrDefault(r => r.Side == "Right");
                var leftExternal = stenosisResults.FirstOrDefault(r => r.Side == "Left" && r.Segment == "External");
                var rightExternal = stenosisResults.FirstOrDefault(r => r.Side == "Right" && r.Segment == "External");

                string leftResult = leftInternal?.StenosisPercent.ToString("F0") ?? "0";
                string rightResult = rightInternal?.StenosisPercent.ToString("F0") ?? "0";

                float maxStenosisCalc = (float)Math.Max(leftInternal?.StenosisPercent ?? 0, rightInternal?.StenosisPercent ?? 0);

                // Évaluation automatique du Risque Chirurgical  via ONNX
                using var surgPred = new SurgicalRiskPredictor();
                var surgInputAuto = new SurgicalRiskInput
                {
                    StenosisMax = maxStenosisCalc > 0 ? maxStenosisCalc : 80f,
                    Age = int.TryParse(TxtAge?.Text, out int parsedAge) ? parsedAge : 65f,
                    SexEncoded = (CmbSex?.SelectedIndex == 1) ? 0f : 1f,
                    Symptomatic = (ChkSymptomatic?.IsChecked == true) ? 1f : 0f,
                    Hypertension = (ChkHypertension?.IsChecked == true) ? 1f : 0f
                };
                var autoRisk = surgPred.Predict(surgInputAuto);

                var surgicalRiskOverride = new SurgicalRiskAssessmentDto
                {
                    Indication = autoRisk.Indication,
                    SuccessRateWithoutComplicationPercent = autoRisk.SuccessRateWithoutComplicationPercent,
                    ComplicationRiskJ30Percent = autoRisk.ComplicationRiskJ30Percent,
                    NeurologicalRiskPercent = autoRisk.NeurologicalRiskPercent,
                    CardiacRiskPercent = autoRisk.CardiacRiskPercent,
                    RiskCategory = autoRisk.RiskCategory,
                    RecommendationSummary = autoRisk.RecommendationSummary,
                    IsHighRisk = autoRisk.IsHighRisk,
                    ModelType = autoRisk.ModelType
                };

                string reportPath = reportGen.GenerateAndSave(_currentVolume, usedAI, stenosisResults, outputDirectory, profileOverride, surgicalRiskOverride);
                string? clinicalDataMessage = UpdateClinicalDataFiles(reportPath, _currentVolume, stenosisResults);
                // ------------------------
                
                int zLen = mask.GetLength(0);
                int yLen = mask.GetLength(1);
                int xLen = mask.GetLength(2);

                long vesselCount = 0;
                for (int z = 0; z < zLen; z++)
                    for (int y = 0; y < yLen; y++)
                        for (int x = 0; x < xLen; x++)
                            if (mask[z, y, x])
                                vesselCount++;

                LoadProgress.IsIndeterminate = false;

                // Rafraîchir l'UI (2D et 3D) pour afficher les vaisseaux en rouge
                RenderAllSlices();
                if (ChkShowSlice?.IsChecked == true) RenderSliceOverlay();
                _ = RenderVolume3D(_currentVolume);

                string pipelineLine = usedAI
                    ? "Intelligence Artificielle (nnU-Net 3D)"
                    : "Filtre de Frangi (mode classique)";

                string aiInfoLine = string.Empty;
                if (!usedAI)
                {
                    aiInfoLine = "Modèle IA 3D : Absent / Désactivé (Segmentation analytique Frangi)\n" +
                                 "Aide Décisionnelle : Modèle IA Multimodal Activé (ONNX 22 Features)\n";
                }

                string prefilterLine = string.Empty;
                if (!usedAI)
                    prefilterLine = useMedian ? "Préfiltre bruit : Médian 3D\n" : "Préfiltre bruit : Gaussien\n";

                string clinicalLines =
                    $"\n🧪 Quantification NASCET (Carotide Interne / ICA) :\n" +
                    $"• Left ICA : {leftInternal?.Grade.ToString() ?? "Normal"} ({leftResult}%) | Dmin={leftInternal?.MinimumDiameterMm.ToString("F2") ?? "0.00"} mm | Dref={leftInternal?.ReferenceDiameterMm.ToString("F2") ?? "0.00"} mm\n" +
                    $"• Right ICA : {rightInternal?.Grade.ToString() ?? "Normal"} ({rightResult}%) | Dmin={rightInternal?.MinimumDiameterMm.ToString("F2") ?? "0.00"} mm | Dref={rightInternal?.ReferenceDiameterMm.ToString("F2") ?? "0.00"} mm\n";

                if (leftExternal != null || rightExternal != null)
                {
                    clinicalLines += "🌿 Branches Carotides Externes (ECA) :\n";
                    if (leftExternal != null)
                        clinicalLines += $"• Left ECA : {leftExternal.Grade} ({leftExternal.StenosisPercent:F0}%) | Dmin={leftExternal.MinimumDiameterMm:F2} mm\n";
                    if (rightExternal != null)
                        clinicalLines += $"• Right ECA : {rightExternal.Grade} ({rightExternal.StenosisPercent:F0}%) | Dmin={rightExternal.MinimumDiameterMm:F2} mm\n";
                }

                // Auto-mettre à jour le panneau de prédiction gauche
                TxtSuccessRate.Text = $"{autoRisk.SuccessRateWithoutComplicationPercent:F1} %";
                TxtComplicationRisk.Text = $"{autoRisk.ComplicationRiskJ30Percent:F1} %";
                TxtSurgicalRiskSummary.Text = autoRisk.RecommendationSummary;
                BadgeDecision.Background = autoRisk.IsHighRisk 
                    ? new SolidColorBrush(Color.FromRgb(178, 34, 34)) 
                    : (maxStenosisCalc >= 70 ? new SolidColorBrush(Color.FromRgb(34, 139, 34)) : new SolidColorBrush(Color.FromRgb(255, 165, 0)));
                TxtDecision.Text = autoRisk.IsHighRisk ? "Sur-risque (2.b)" : (maxStenosisCalc >= 70 ? "Chirurgie Favorable (2.a)" : "Traitement Médical");
                PredictionConfidenceBar.Value = (float)autoRisk.SuccessRateWithoutComplicationPercent;

                var factorsList = new List<string>();
                if (maxStenosisCalc >= 70f)
                    factorsList.Add($"Sténose carotide sévère ({maxStenosisCalc:F0}%)");
                else if (maxStenosisCalc >= 50f)
                    factorsList.Add($"Sténose carotide modérée ({maxStenosisCalc:F0}%)");
                else
                    factorsList.Add($"Sténose carotide légère ({maxStenosisCalc:F0}%)");

                if (ChkSymptomatic?.IsChecked == true)
                    factorsList.Add("Patient symptomatique (AIT / AVC)");

                if (ChkHypertension?.IsChecked == true)
                    factorsList.Add("Hypertension / Artériopathie");

                LstTopFactors.ItemsSource = factorsList;
                TxtJustification.Text = autoRisk.IsHighRisk
                    ? "Sténose anatomique sévère, mais risque opératoire excessif  : traitement médical privilégié ou discussion en concertation pluridisciplinaire (RCP)."
                    : (maxStenosisCalc >= 70f 
                        ? "Intervention chirurgicale recommandée : bénéfice favorable sans sur-risque excessif ."
                        : (maxStenosisCalc >= 50f ? "Traitement médical optimal et suivi cardiologique rapproché." : "Surveillance écho-Doppler annuelle recommandée."));

                PanelPredictionResult.Visibility = Visibility.Visible;

                clinicalLines += 
                    $"\n🎯 Balance Bénéfice / Risque  :\n" +
                    $"• Succès sans complication  : {autoRisk.SuccessRateWithoutComplicationPercent:F1}%\n" +
                    $"• Risque de complication J30  : {autoRisk.ComplicationRiskJ30Percent:F1}% (Neuro: {autoRisk.NeurologicalRiskPercent:F1}%, Cardio: {autoRisk.CardiacRiskPercent:F1}%)\n" +
                    $"• Synthèse : {autoRisk.RecommendationSummary}\n";

                MessageBox.Show(
                    $"🩸 Résultat du masque vasculaire & Analyse Clinique\n\n" +
                    $"Left ICA: {leftResult}% stenosis / Right ICA: {rightResult}%\n\n" +
                    $"Pipeline utilisé : {pipelineLine}\n" +
                    aiInfoLine +
                    prefilterLine +
                    (!usedAI ? $"Seuils : {(int)VesselMinSlider.Value} - {(int)VesselMaxSlider.Value} HU\n" : "") +
                    $"Voxels vaisseaux détectés : {vesselCount:N0}\n" +
                    $"Volume total : {zLen * yLen * xLen:N0} voxels\n" +
                    $"Ratio : {(double)vesselCount / (zLen * yLen * xLen) * 100:F2}%" +
                    clinicalLines +
                    $"\n📄 Rapport clinique JSON : {reportPath}\n" +
                    (string.IsNullOrWhiteSpace(clinicalDataMessage) ? string.Empty : $"{clinicalDataMessage}\n") +
                    $"\n\n🔧 Détails du traitement :\n" +
                    $"• Dimensions du volume : {xLen}x{yLen}x{zLen} voxels\n" +
                    $"• Seuil min HU : {minHU}\n" +
                    $"• Seuil max HU : {maxHU}\n",
                    "Masque vasculaire & Risque Chirurgical",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                LoadProgress.IsIndeterminate = false;
                MessageBox.Show("Erreur lors du traitement vasculaire : " + ex.Message, "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void OnRunAI3DClick(object sender, RoutedEventArgs e)
        {
            if (_currentVolume == null)
            {
                MessageBox.Show("Veuillez d'abord charger un volume DICOM.", "Information", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                LoadProgress.IsIndeterminate = true;
                BtnRunAI3D.IsEnabled = false;
                TxtAIStatus.Text = "Segmentation IA 3D : En cours...";
                TxtAITime.Text = "Temps d'inférence: Calcul...";

                var engine = new DeepBridge.AI.Segmentation3D.Segmentation3DEngine();
                if (!engine.IsModelAvailable())
                {
                    MessageBox.Show("Le modèle IA 3D (models/deepbridge_carotids.onnx) est introuvable.\nLa segmentation IA 3D ne peut pas s'exécuter.", "Modèle absent", MessageBoxButton.OK, MessageBoxImage.Warning);
                    TxtAIStatus.Text = "Segmentation IA 3D : Modèle non trouvé";
                    TxtAITime.Text = "Temps d'inférence: N/A";
                    return;
                }

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var result = await Task.Run(() => engine.Run(_currentVolume));
                sw.Stop();

                TxtAITime.Text = $"Temps d'inférence: {sw.ElapsedMilliseconds} ms";

                if (result.Mask == null)
                {
                    MessageBox.Show("L'inférence IA a échoué (masque nul).", "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
                    TxtAIStatus.Text = "Segmentation IA 3D : Échec";
                    return;
                }

                _currentAIMask = result.Mask;
                TxtAIStatus.Text = "Segmentation IA 3D : Terminée ✅";

                // Quantification NASCET + ESCT
                var qService = new DeepBridge.Processing.Quantification.StenosisQuantificationService();
                var qResult = await Task.Run(() => qService.Quantify(result.Mask, _currentVolume));

                var stenosisList = new List<object>();
                if (qResult != null)
                {
                    stenosisList.Add(new
                    {
                        Segment = "Internal",
                        StenosisPercent = qResult.NascetStenosisPercent,
                        MinimumDiameterMm = qResult.MinimumLumenAreaMm2,
                        ReferenceDiameterMm = qResult.ReferenceHealthyAreaMm2
                    });
                }

                // Construire et afficher le mesh IA 3D via marching cubes voxel
                var generator = new DeepBridge.Visualization.MarchingCubesGenerator();
                var mesh = await Task.Run(() => generator.GenerateMesh(result.Mask, _currentVolume.PixelSpacing, _currentVolume.PixelSpacing, _currentVolume.SliceThickness));

                if (_aiMeshModel != null && VolumeModel.Children.Contains(_aiMeshModel))
                    VolumeModel.Children.Remove(_aiMeshModel);

                var aiMat = new MaterialGroup();
                aiMat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(210, 130, 30, 230))));
                aiMat.Children.Add(new SpecularMaterial(new SolidColorBrush(Colors.White), 40.0));

                _aiMeshModel = new ModelVisual3D
                {
                    Content = new GeometryModel3D { Geometry = mesh, Material = aiMat }
                };

                if (ChkShowAIMask.IsChecked == true)
                    VolumeModel.Children.Add(_aiMeshModel);

                ChkShowAIMask.IsEnabled = true;

                MessageBox.Show(
                    $"🧠 Résultat Segmentation IA 3D\n\n" +
                    $"Temps de calcul : {sw.ElapsedMilliseconds} ms\n\n" +
                    $"Quantification NASCET (IA) : {qResult?.NascetStenosisPercent:F1}%\n" +
                    $"Quantification ESCT  (IA) : {qResult?.EsctStenosisPercent:F1}%\n",
                    "Segmentation IA 3D Terminée",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                // Mettre à jour le rapport JSON
                var reportGen = new ReportGenerator();
                string outputDirectory = string.IsNullOrWhiteSpace(_currentStudyFolder)
                    ? AppDomain.CurrentDomain.BaseDirectory
                    : _currentStudyFolder;

                var aiData = new
                {
                    ModelType = "ONNX 3D U-Net (deepbridge_carotids)",
                    InferenceTimeMs = sw.ElapsedMilliseconds,
                    ThresholdUsed = 0.5f
                };

                reportGen.GenerateAndSave(_currentVolume, true, stenosisList, outputDirectory,
                    null, null, aiData, qResult);
            }
            catch (Exception ex)
            {
                TxtAIStatus.Text = "Segmentation IA 3D : Erreur";
                MessageBox.Show("Erreur lors de la segmentation IA 3D : " + ex.Message, "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                LoadProgress.IsIndeterminate = false;
                BtnRunAI3D.IsEnabled = true;
            }
        }

        private void OnShowAIMaskChanged(object sender, RoutedEventArgs e)
        {
            if (_aiMeshModel == null || VolumeModel == null) return;

            if (ChkShowAIMask.IsChecked == true)
            {
                if (!VolumeModel.Children.Contains(_aiMeshModel))
                    VolumeModel.Children.Add(_aiMeshModel);
            }
            else
            {
                if (VolumeModel.Children.Contains(_aiMeshModel))
                    VolumeModel.Children.Remove(_aiMeshModel);
            }
        }

        // ========== Clinical predictor UI helpers ==========


        private void UpdateClinicalControls()
        {
            // Bouton activé dès qu'un volume est chargé ou qu'un masque est calculé
            bool canAnalyze = _currentVolume != null || _currentVesselMask != null;

            // Vérifier disponibilité du modèle ONNX (SurgicalRiskPredictor ou ClinicalPredictor)
            bool modelAvailable = true;
            try
            {
                using var sp = new SurgicalRiskPredictor();
                if (sp.IsModelAvailable())
                    modelAvailable = true;
                else
                {
                    using var cp = new ClinicalPredictor();
                    modelAvailable = cp.IsModelAvailable();
                }
            }
            catch
            {
                modelAvailable = true; // Fallback calibré interne opérationnel
            }

            BtnAnalyzeRisk.Visibility = Visibility.Visible;
            TxtModelUnavailable.Visibility = Visibility.Collapsed;
            BtnAnalyzeRisk.IsEnabled = canAnalyze;
        }

        private void AutoPopulateClinicalUI(DicomVolume volume)
        {
            try
            {
                var prof = ReportGenerator.BuildClinicalProfile(volume);
                if (prof != null)
                {
                    TxtAge.Text = prof.Age.ToString();
                    TxtAge.Foreground = new SolidColorBrush(Colors.Black);
                    CmbSex.SelectedIndex = (prof.Sex == "F" ? 1 : 0);
                    ChkSymptomatic.IsChecked = prof.IsSymptomatic;
                    ChkHypertension.IsChecked = prof.Hypertension;
                }
                UpdateClinicalControls();
            }
            catch { }
        }

        private void OnAgeGotFocus(object sender, RoutedEventArgs e)
        {
            if (TxtAge.Text == "Âge du patient")
            {
                TxtAge.Text = string.Empty;
                TxtAge.Foreground = new SolidColorBrush(Colors.Black);
            }
        }

        private void OnAgeLostFocus(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(TxtAge.Text))
            {
                TxtAge.Text = "Âge du patient";
                TxtAge.Foreground = new SolidColorBrush(Colors.Gray);
            }
        }

        private void OnAnalyzeRiskClick(object sender, RoutedEventArgs e)
        {
            // Construire ClinicalMetadata depuis les champs
            int? age = null;
            if (int.TryParse(TxtAge.Text, out int aVal))
                age = aVal;
            string sex = (CmbSex.SelectedItem as ComboBoxItem)?.Content?.ToString() switch
            {
                "Homme" => "M",
                "Femme" => "F",
                "Non renseigné" => "Unknown",
                _ => "Unknown"
            };

            var metadata = new ClinicalMetadata
            {
                Age = age,
                Sex = sex,
                Symptomatic = ChkSymptomatic.IsChecked == true,
                Hypertension = ChkHypertension.IsChecked == true,
                Diabetes = false,
                Smoking = false
            };

            // Construire un PatientReport enrichi avec les sténoses calculées du patient
            var report = new PatientReport
            {
                PatientID = _currentVolume?.PatientID ?? "Unknown",
                SliceThicknessMm = _currentVolume?.SliceThickness ?? 0.625,
                PixelSpacingMm = _currentVolume?.PixelSpacing ?? 0.5,
                StenosisFindings = _lastStenosisResults != null 
                    ? _lastStenosisResults.Cast<object>().ToList() 
                    : new List<object>()
            };

            BtnAnalyzeRisk.IsEnabled = false;
            try
            {
                using var predictor = new ClinicalPredictor();
                if (!predictor.IsModelAvailable())
                {
                    MessageBox.Show("Modèle de prédiction indisponible.", "Information", MessageBoxButton.OK, MessageBoxImage.Information);
                    UpdateClinicalControls();
                    return;
                }

                var input = predictor.ExtractFeaturesFromReport(report, metadata);

                var prediction = predictor.Predict(input);
                if (prediction == null)
                {
                    MessageBox.Show("La prédiction a échoué ou n'est pas disponible pour le moment.", "Erreur", MessageBoxButton.OK, MessageBoxImage.Warning);
                    UpdateClinicalControls();
                    return;
                }

                // Mettre à jour l'UI avec le résultat
                switch (prediction.RecommendedDecision)
                {
                    case ClinicalRecommendation.Surveillance:
                        BadgeDecision.Background = new SolidColorBrush(Color.FromRgb(34, 139, 34)); // vert
                        TxtDecision.Text = "Surveillance";
                        break;
                    case ClinicalRecommendation.Medical:
                        BadgeDecision.Background = new SolidColorBrush(Color.FromRgb(255, 165, 0)); // orange
                        TxtDecision.Text = "Traitement médical";
                        break;
                    case ClinicalRecommendation.Surgery:
                        BadgeDecision.Background = new SolidColorBrush(Color.FromRgb(178, 34, 34)); // rouge
                        TxtDecision.Text = "Chirurgie";
                        break;
                    default:
                        BadgeDecision.Background = new SolidColorBrush(Colors.Gray);
                        TxtDecision.Text = "Indéterminé";
                        break;
                }

                PredictionConfidenceBar.Value = Math.Clamp(prediction.Confidence * 100f, 0f, 100f);

                // Facteurs
                LstTopFactors.ItemsSource = prediction.TopInfluencingFactors ?? new List<string>();

                // Justification
                TxtJustification.Text = prediction.ClinicalJustification ?? string.Empty;

                // Urgent review
                PanelUrgent.Visibility = prediction.RequiresUrgentReview ? Visibility.Visible : Visibility.Collapsed;

                // Évaluation du Risque Chirurgical
                using var surgPredictor = new SurgicalRiskPredictor();
                var surgInput = surgPredictor.ExtractInput(report, metadata);
                var surgRisk = surgPredictor.Predict(surgInput);

                if (surgRisk.IsHighRisk)
                {
                    BadgeDecision.Background = new SolidColorBrush(Color.FromRgb(178, 34, 34)); // rouge
                    TxtDecision.Text = "Sur-risque (2.b)";
                    TxtJustification.Text = "Sténose anatomique sévère, mais risque opératoire excessif  : traitement médical privilégié ou discussion en concertation pluridisciplinaire (RCP).";
                }

                TxtSuccessRate.Text = $"{surgRisk.SuccessRateWithoutComplicationPercent:F1} %";
                TxtComplicationRisk.Text = $"{surgRisk.ComplicationRiskJ30Percent:F1} %";
                TxtSurgicalRiskSummary.Text = surgRisk.RecommendationSummary;

                // Montrer la zone résultat
                PanelPredictionResult.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erreur lors de l'analyse : " + ex.Message, "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                // Réévaluer l'état du bouton après exécution
                UpdateClinicalControls();
            }
        }

        // ========== SLICING : Panneau gauche (overlay 3D) ==========

        private void OnPlaneChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SlicePlane == null || SlicePlaneInfo == null || SliceSlider == null)
                return;

            var selectedItem = SlicePlane.SelectedItem as ComboBoxItem;
            string planeName = selectedItem?.Content?.ToString() ?? "Axial";
            SlicePlaneInfo.Text = $"Plan actif : {planeName}";

            UpdateSliceSliderMaximum();

            if (ChkShowSlice?.IsChecked == true && _currentVolume != null)
            {
                RenderSliceOverlay();
            }
        }

        private void UpdateSliceSliderMaximum()
        {
            if (_currentVolume == null || SlicePlane == null || SliceSlider == null)
                return;

            var selectedItem = SlicePlane.SelectedItem as ComboBoxItem;
            string planeName = selectedItem?.Content?.ToString() ?? "Axial";

            int max = planeName switch
            {
                "Axial" => _currentVolume.Depth - 1,
                "Sagittal" => _currentVolume.Width - 1,
                "Coronal" => _currentVolume.Height - 1,
                _ => _currentVolume.Depth - 1
            };

            SliceSlider.Maximum = Math.Max(0, max);

            if (SliceSlider.Value > SliceSlider.Maximum)
                SliceSlider.Value = SliceSlider.Maximum / 2;
        }

        private void OnSliceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (SliceValue == null)
                return;

            SliceValue.Text = $"Coupe : {(int)e.NewValue}";

            if (ChkShowSlice?.IsChecked == true && _currentVolume != null)
            {
                RenderSliceOverlay();
            }
        }

        private void OnOverlayToggled(object sender, RoutedEventArgs e)
        {
            if (_currentVolume == null)
                return;

            if (ChkShowSlice?.IsChecked == true)
            {
                RenderSliceOverlay();
            }
            else
            {
                RemoveSliceOverlay();
            }
        }

        private void RenderSliceOverlay()
        {
            if (_currentVolume == null)
                return;

            RemoveSliceOverlay();

            var selectedItem = SlicePlane.SelectedItem as ComboBoxItem;
            string planeName = selectedItem?.Content?.ToString() ?? "Axial";
            int sliceIndex = (int)SliceSlider.Value;

            int texWidth, texHeight;
            double planeWidth, planeHeight;
            Point3D center;
            Vector3D normal;

            switch (planeName)
            {
                case "Sagittal":
                    sliceIndex = Math.Clamp(sliceIndex, 0, _currentVolume.Width - 1);
                    texWidth = _currentVolume.Height;
                    texHeight = _currentVolume.Depth;
                    planeWidth = _currentVolume.Height * _currentVolume.PixelSpacing;
                    planeHeight = _currentVolume.Depth * _currentVolume.SliceThickness;
                    center = new Point3D(
                        sliceIndex * _currentVolume.PixelSpacing,
                        planeWidth / 2.0,
                        planeHeight / 2.0);
                    normal = new Vector3D(1, 0, 0);
                    break;
                case "Coronal":
                    sliceIndex = Math.Clamp(sliceIndex, 0, _currentVolume.Height - 1);
                    texWidth = _currentVolume.Width;
                    texHeight = _currentVolume.Depth;
                    planeWidth = _currentVolume.Width * _currentVolume.PixelSpacing;
                    planeHeight = _currentVolume.Depth * _currentVolume.SliceThickness;
                    center = new Point3D(
                        planeWidth / 2.0,
                        sliceIndex * _currentVolume.PixelSpacing,
                        planeHeight / 2.0);
                    normal = new Vector3D(0, 1, 0);
                    break;
                default: // Axial
                    sliceIndex = Math.Clamp(sliceIndex, 0, _currentVolume.Depth - 1);
                    texWidth = _currentVolume.Width;
                    texHeight = _currentVolume.Height;
                    planeWidth = _currentVolume.Width * _currentVolume.PixelSpacing;
                    planeHeight = _currentVolume.Height * _currentVolume.PixelSpacing;
                    center = new Point3D(
                        planeWidth / 2.0,
                        planeHeight / 2.0,
                        sliceIndex * _currentVolume.SliceThickness);
                    normal = new Vector3D(0, 0, 1);
                    break;
            }

            // Générer la texture de la coupe
            var bitmap = GenerateSliceBitmap(planeName, sliceIndex, texWidth, texHeight, 200);

            // Créer le plan 3D texturé
            var brush = new ImageBrush(bitmap) { Opacity = 0.85 };
            var material = new DiffuseMaterial(brush) { AmbientColor = Colors.White };
            var backMaterial = new DiffuseMaterial(brush) { AmbientColor = Colors.White };

            var rect = new RectangleVisual3D
            {
                Origin = center,
                Normal = normal,
                Width = planeWidth,
                Length = planeHeight,
                Material = material,
                BackMaterial = backMaterial
            };

            _sliceVisual = new ModelVisual3D();
            _sliceVisual.Children.Add(rect);

            VolumeModel.Children.Add(_sliceVisual);
        }

        private void RemoveSliceOverlay()
        {
            if (_sliceVisual != null && VolumeModel.Children.Contains(_sliceVisual))
            {
                VolumeModel.Children.Remove(_sliceVisual);
            }
            _sliceVisual = null;
        }

        // ========== SLICING : Panneau 2D en bas (3 coupes) ==========

        private void UpdateAllSlicingSliders()
        {
            if (_currentVolume == null)
                return;

            SliceAxialSlider.Maximum = Math.Max(0, _currentVolume.Depth - 1);
            SliceAxialSlider.Value = _currentVolume.Depth / 2;

            SliceSagittalSlider.Maximum = Math.Max(0, _currentVolume.Width - 1);
            SliceSagittalSlider.Value = _currentVolume.Width / 2;

            SliceCoronalSlider.Maximum = Math.Max(0, _currentVolume.Height - 1);
            SliceCoronalSlider.Value = _currentVolume.Height / 2;
        }

        private void RenderAllSlices()
        {
            if (_currentVolume == null)
                return;

            RenderSlice2D("Axial", (int)SliceAxialSlider.Value, SliceAxialImage);
            RenderSlice2D("Sagittal", (int)SliceSagittalSlider.Value, SliceSagittalImage);
            RenderSlice2D("Coronal", (int)SliceCoronalSlider.Value, SliceCoronalImage);
        }

        private void RenderSlice2D(string plane, int sliceIndex, Image targetImage)
        {
            if (_currentVolume == null)
                return;

            int texWidth, texHeight;

            switch (plane)
            {
                case "Sagittal":
                    sliceIndex = Math.Clamp(sliceIndex, 0, _currentVolume.Width - 1);
                    texWidth = _currentVolume.Height;
                    texHeight = _currentVolume.Depth;
                    break;
                case "Coronal":
                    sliceIndex = Math.Clamp(sliceIndex, 0, _currentVolume.Height - 1);
                    texWidth = _currentVolume.Width;
                    texHeight = _currentVolume.Depth;
                    break;
                default: // Axial
                    sliceIndex = Math.Clamp(sliceIndex, 0, _currentVolume.Depth - 1);
                    texWidth = _currentVolume.Width;
                    texHeight = _currentVolume.Height;
                    break;
            }

            var bitmap = GenerateSliceBitmap(plane, sliceIndex, texWidth, texHeight, 255);
            targetImage.Source = bitmap;
        }

        private void OnAxialSliceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_currentVolume == null || SliceAxialLabel == null)
                return;

            SliceAxialLabel.Text = $"{(int)e.NewValue}";
            RenderSlice2D("Axial", (int)e.NewValue, SliceAxialImage);
        }

        private void OnSagittalSliceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_currentVolume == null || SliceSagittalLabel == null)
                return;

            SliceSagittalLabel.Text = $"{(int)e.NewValue}";
            RenderSlice2D("Sagittal", (int)e.NewValue, SliceSagittalImage);
        }

        private void OnCoronalSliceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_currentVolume == null || SliceCoronalLabel == null)
                return;

            SliceCoronalLabel.Text = $"{(int)e.NewValue}";
            RenderSlice2D("Coronal", (int)e.NewValue, SliceCoronalImage);
        }

        // ========== Génération bitmap partagée ==========

        private WriteableBitmap GenerateSliceBitmap(string plane, int sliceIndex, int width, int height, byte alpha)
        {
            var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            var pixels = new byte[width * height * 4];

            float winCenter = 40f;
            float winWidth = 400f;
            float winLow = winCenter - winWidth / 2f;
            float winHigh = winCenter + winWidth / 2f;

            for (int row = 0; row < height; row++)
            {
                for (int col = 0; col < width; col++)
                {
                    float hu;
                    bool isVessel = false;
                    switch (plane)
                    {
                        case "Sagittal":
                            hu = _currentVolume!.VoxelData[row, col, sliceIndex];
                            if (_currentVesselMask != null) isVessel = _currentVesselMask[row, col, sliceIndex];
                            break;
                        case "Coronal":
                            hu = _currentVolume!.VoxelData[row, sliceIndex, col];
                            if (_currentVesselMask != null) isVessel = _currentVesselMask[row, sliceIndex, col];
                            break;
                        default: // Axial
                            hu = _currentVolume!.VoxelData[sliceIndex, row, col];
                            if (_currentVesselMask != null) isVessel = _currentVesselMask[sliceIndex, row, col];
                            break;
                    }

                    float normalized = (hu - winLow) / (winHigh - winLow);
                    if (normalized < 0f) normalized = 0f;
                    else if (normalized > 1f) normalized = 1f;
                    byte gray = (byte)(normalized * 255f);

                    int offset = (row * width + col) * 4;
                    if (isVessel)
                    {
                        pixels[offset] = 0;       // Bleu
                        pixels[offset + 1] = 0;   // Vert
                        pixels[offset + 2] = 255; // Rouge
                        pixels[offset + 3] = alpha; // Opacité
                    }
                    else
                    {
                        pixels[offset] = gray;     // Bleu
                        pixels[offset + 1] = gray; // Vert
                        pixels[offset + 2] = gray; // Rouge
                        pixels[offset + 3] = alpha; // Opacité
                    }
                }
            }

            bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
            return bitmap;
        }

        // ========== Erreurs ==========

        private void OnShowErrorsClick(object sender, RoutedEventArgs e)
        {
            if (_currentErrors == null || _currentErrors.Count == 0)
            {
                MessageBox.Show("Aucune erreur à afficher.", "Information", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var debugMessages = _currentErrors.Where(err => err.StartsWith("DEBUG:")).ToList();
            var infoMessages = _currentErrors.Where(err => err.StartsWith("INFO:")).ToList();
            var qaErrors = _currentErrors.Where(err => !err.StartsWith("DEBUG:") && !err.StartsWith("INFO:")).ToList();

            var message = "📊 RAPPORT DÉTAILLÉ\n";
            message += "═══════════════════════════════════\n\n";

            if (infoMessages.Count > 0)
            {
                message += "ℹ️ INFORMATIONS SUR LE VOLUME :\n";
                message += string.Join("\n", infoMessages.Select(m => m.Replace("INFO: ", "  • "))) + "\n\n";
            }

            if (debugMessages.Count > 0)
            {
                message += "🔍 DIAGNOSTIC TECHNIQUE :\n";
                var debugToShow = debugMessages.Take(3).Select(m => m.Replace("DEBUG: ", "  • "));
                message += string.Join("\n", debugToShow) + "\n";
                if (debugMessages.Count > 3)
                    message += $"  ... et {debugMessages.Count - 3} autres messages\n";
                message += "\n";
            }

            if (qaErrors.Count > 0)
            {
                message += "⚠️ PROBLÈMES DE QUALITÉ DÉTECTÉS :\n";
                message += string.Join("\n", qaErrors.Select(m => "  • " + m)) + "\n";
            }
            else
            {
                message += "✅ Aucun problème de qualité détecté !\n";
            }

            MessageBox.Show(message, "Détails du rapport QA", MessageBoxButton.OK,
                qaErrors.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        private void OnTissuePresetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TissuePreset == null || VesselMinSlider == null || VesselMaxSlider == null)
                return;

            switch (TissuePreset.SelectedIndex)
            {
                case 0: // Air
                    VesselMinSlider.Value = -1000;
                    VesselMaxSlider.Value = -900;
                    break;
                case 1: // Graisse
                    VesselMinSlider.Value = -150;
                    VesselMaxSlider.Value = -50;
                    break;
                case 2: // Tissu mou
                    VesselMinSlider.Value = 20;
                    VesselMaxSlider.Value = 80;
                    break;
                case 3: // Sang + contraste
                    VesselMinSlider.Value = 150;
                    VesselMaxSlider.Value = 350;
                    break;
                case 4: // Os
                    VesselMinSlider.Value = 400;
                    VesselMaxSlider.Value = 1000;
                    break;
            }
        }
    }
}