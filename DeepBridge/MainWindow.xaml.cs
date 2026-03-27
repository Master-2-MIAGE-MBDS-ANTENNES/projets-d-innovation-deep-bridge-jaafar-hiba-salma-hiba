using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Collections.Generic;
using DeepBridge.Core.Services;
using DeepBridge.Core.Models;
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
                    var debugMessages = errors.Where(e => e.StartsWith("DEBUG:")).ToList();
                    var infoMessages = errors.Where(e => e.StartsWith("INFO:")).ToList();
                    var realErrors = errors.Where(e => !e.StartsWith("DEBUG:") && !e.StartsWith("INFO:")).ToList();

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

                    // Afficher le bouton des erreurs seulement s'il y a des infos ou erreurs
                    if (errors.Count > 0)
                    {
                        BtnShowErrors.Visibility = Visibility.Visible;
                    }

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

        private void OnShowErrorsClick(object sender, RoutedEventArgs e)
        {
            if (_currentErrors == null || _currentErrors.Count == 0)
            {
                MessageBox.Show("Aucune erreur à afficher.", "Information", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Séparer les messages par type
            var debugMessages = _currentErrors.Where(err => err.StartsWith("DEBUG:")).ToList();
            var infoMessages = _currentErrors.Where(err => err.StartsWith("INFO:")).ToList();
            var qaErrors = _currentErrors.Where(err => !err.StartsWith("DEBUG:") && !err.StartsWith("INFO:")).ToList();

            var message = "📊 RAPPORT DÉTAILLÉ\n";
            message += "═══════════════════════════════════\n\n";

            // Messages INFO (informations sur le volume)
            if (infoMessages.Count > 0)
            {
                message += "ℹ️ INFORMATIONS SUR LE VOLUME :\n";
                message += string.Join("\n", infoMessages.Select(m => m.Replace("INFO: ", "  • "))) + "\n\n";
            }

            // Messages DEBUG (diagnostic technique)
            if (debugMessages.Count > 0)
            {
                message += "🔍 DIAGNOSTIC TECHNIQUE :\n";
                var debugToShow = debugMessages.Take(3).Select(m => m.Replace("DEBUG: ", "  • "));
                message += string.Join("\n", debugToShow) + "\n";
                if (debugMessages.Count > 3)
                    message += $"  ... et {debugMessages.Count - 3} autres messages\n";
                message += "\n";
            }

            // Vraies erreurs QA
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