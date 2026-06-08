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

                    

                    // Afficher le bouton des erreurs seulement s'il y a des infos ou erreurs
                    if (errors.Count > 0)
                    {
                        BtnShowErrors.Visibility = Visibility.Visible;
                    }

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
                        Color = Colors.Cyan,
                        Size = 2.0
                    };
                    pointsVisual.Points = new Point3DCollection(points);

                    VolumeModel.Children.Add(pointsVisual);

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

                // --- FILTRE DE FRANGI ET STENOSE ---
                var vesselProcessor = new VesselnessProcessor(FrangiParameters.FastDebug());
                var vesselResult = await Task.Run(() => vesselProcessor.Process(_currentVolume, minHU, maxHU, useMedian));
                
                var mask = await Task.Run(() => VesselnessProcessor.Threshold(vesselResult.VesselMap, 0.15f));

                var plaqueDetector = new PlaqueDetector();
                var plaqueMask = await Task.Run(() => plaqueDetector.Detect(_currentVolume));

                var stenosisQuantifier = new StenosisQuantifier();
                var stenosisResults = await Task.Run(() => stenosisQuantifier.Compute(mask, plaqueMask, _currentVolume));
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

                string leftResult = stenosisResults.FirstOrDefault(r => r.Side == "Left")?.StenosisPercent.ToString("F0") ?? "0";
                string rightResult = stenosisResults.FirstOrDefault(r => r.Side == "Right")?.StenosisPercent.ToString("F0") ?? "0";

                MessageBox.Show(
                    $"🩸 Résultat du masque vasculaire\n\n" +
                    $"Left carotid: {leftResult}% stenosis / Right: {rightResult}%\n\n" +
                    $"Filtre utilisé : {(useMedian ? "Médian 3D" : "Gaussien")}\n" +
                    $"Seuils : {(int)VesselMinSlider.Value} - {(int)VesselMaxSlider.Value} HU\n" +
                    $"Voxels vaisseaux détectés : {vesselCount:N0}\n" +
                    $"Volume total : {zLen * yLen * xLen:N0} voxels\n" +
                    $"Ratio : {(double)vesselCount / (zLen * yLen * xLen) * 100:F2}%" +
                    $"\n\n🔧 Détails du traitement :\n" +
                    $"• Dimensions du volume : {xLen}x{yLen}x{zLen} voxels\n" +
                    $"• Seuil min HU : {minHU}\n" +
                    $"• Seuil max HU : {maxHU}\n",
                    "Masque vasculaire",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                LoadProgress.IsIndeterminate = false;
                MessageBox.Show("Erreur lors du traitement vasculaire : " + ex.Message, "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
            }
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
                    switch (plane)
                    {
                        case "Sagittal":
                            hu = _currentVolume!.VoxelData[row, col, sliceIndex];
                            break;
                        case "Coronal":
                            hu = _currentVolume!.VoxelData[row, sliceIndex, col];
                            break;
                        default: // Axial
                            hu = _currentVolume!.VoxelData[sliceIndex, row, col];
                            break;
                    }

                    float normalized = (hu - winLow) / (winHigh - winLow);
                    if (normalized < 0f) normalized = 0f;
                    else if (normalized > 1f) normalized = 1f;
                    byte gray = (byte)(normalized * 255f);

                    int offset = (row * width + col) * 4;
                    pixels[offset] = gray;     // B
                    pixels[offset + 1] = gray; // G
                    pixels[offset + 2] = gray; // R
                    pixels[offset + 3] = alpha; // A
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
    }
}