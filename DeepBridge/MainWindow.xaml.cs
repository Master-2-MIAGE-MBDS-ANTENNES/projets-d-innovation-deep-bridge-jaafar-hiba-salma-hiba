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
		private HUProcessor _huProcessor = null;
		private string _lastLoadedPath = null;
		private float[,,] _normalizedVolume = null;
		private int _currentSlice = 0;
		private int _vesselMin = 150;
		private int _vesselMax = 350;
		private int _windowLow = -100;
		private int _windowHigh = 500;
		private System.Drawing.Color _overlayColor = System.Drawing.Color.Red;
		private int _overlayAlpha = 200;
		private string _plane = "Axial";

		public MainWindow()
		{
			InitializeComponent();
		}

		private void OnVesselThresholdChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
		{
			_vesselMin = (int)VesselMinSlider.Value;
			_vesselMax = (int)VesselMaxSlider.Value;
			VesselMinValue.Text = _vesselMin.ToString();
			VesselMaxValue.Text = _vesselMax.ToString();
			UpdateSliceDisplay();
		}

		private void OnWindowChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
		{
			_windowLow = (int)WindowLowSlider.Value;
			_windowHigh = (int)WindowHighSlider.Value;
			WindowLowValue.Text = _windowLow.ToString();
			WindowHighValue.Text = _windowHigh.ToString();
			UpdateSliceDisplay();
		}

		private void OnOverlayColorChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
		{
			var item = OverlayColorCombo.SelectedItem as System.Windows.Controls.ComboBoxItem;
			if (item != null)
			{
				switch (item.Content.ToString())
				{
					case "Red": _overlayColor = System.Drawing.Color.Red; break;
					case "Green": _overlayColor = System.Drawing.Color.Green; break;
					case "Blue": _overlayColor = System.Drawing.Color.Blue; break;
					case "Cyan": _overlayColor = System.Drawing.Color.Cyan; break;
					default: _overlayColor = System.Drawing.Color.Red; break;
				}
			}
			UpdateSliceDisplay();
		}

		private void OnOverlayAlphaChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
		{
			_overlayAlpha = (int)OverlayAlphaSlider.Value;
			UpdateSliceDisplay();
		}

		private void OnPlaneChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
		{
			var item = PlaneCombo.SelectedItem as System.Windows.Controls.ComboBoxItem;
			if (item == null) return;
			_plane = item.Content.ToString();
			if (_currentVolume != null)
			{
				if (_plane == "Axial") { SliceSlider.Minimum = 0; SliceSlider.Maximum = Math.Max(0, _currentVolume.Depth - 1); SliceSlider.Value = _currentVolume.Depth/2; }
				else if (_plane == "Sagittal") { SliceSlider.Minimum = 0; SliceSlider.Maximum = Math.Max(0, _currentVolume.Width - 1); SliceSlider.Value = _currentVolume.Width/2; }
				else { SliceSlider.Minimum = 0; SliceSlider.Maximum = Math.Max(0, _currentVolume.Height - 1); SliceSlider.Value = _currentVolume.Height/2; }
			}
			UpdateSliceDisplay();
		}

		private void OnSliceChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
		{
			if (SliceSlider == null) return;
			int z = (int)SliceSlider.Value;
			_currentSlice = z;
			UpdateSliceDisplay();
		}

		private void OnOverlayToggled(object sender, RoutedEventArgs e)
		{
			UpdateSliceDisplay();
		}

		private void UpdateSliceDisplay()
		{
			if (_currentVolume == null) return;
			int z = _currentSlice;
			int width = _currentVolume.Width;
			int height = _currentVolume.Height;

			// source normalized (0..1)
			float[,,] normalized = null;
			bool[,,] mask = null;
			if (_normalizedVolume != null)
			{
				normalized = _normalizedVolume;
				mask = _huProcessor?.VesselMask;
			}
			else if (_huProcessor != null && _huProcessor.FilteredVolume != null)
			{
				// compute normalized from filtered on the fly
				int d = _huProcessor.FilteredVolume.GetLength(0);
				int h = _huProcessor.FilteredVolume.GetLength(1);
				int w = _huProcessor.FilteredVolume.GetLength(2);
				normalized = new float[d,h,w];
				for (int zz=0; zz<d; zz++)
					for (int y=0;y<h;y++)
						for (int x=0;x<w;x++)
						{
							float v = _huProcessor.FilteredVolume[zz,y,x];
							float v2 = v < -100f ? -100f : (v > 500f ? 500f : v);
							normalized[zz,y,x] = (v2 + 100f) / 600f;
						}
				mask = _huProcessor.VesselMask;
			}
			else
			{
				// fallback: from raw volume
				int d = _currentVolume.Depth;
				int h = _currentVolume.Height;
				int w = _currentVolume.Width;
				normalized = new float[d,h,w];
				for (int zz=0; zz<d; zz++)
					for (int y=0;y<h;y++)
						for (int x=0;x<w;x++)
						{
							float v = _currentVolume.VoxelData[zz,y,x];
							float v2 = v < -100f ? -100f : (v > 500f ? 500f : v);
							normalized[zz,y,x] = (v2 + 100f) / 600f;
						}
				// mask from raw threshold
				mask = new bool[d,h,w];
				for (int zz=0; zz<d; zz++)
					for (int y=0;y<h;y++)
						for (int x=0;x<w;x++)
						mask[zz,y,x] = (_currentVolume.VoxelData[zz,y,x] >= 150f && _currentVolume.VoxelData[zz,y,x] <= 350f);
			}

			// build bitmap for slice z
			int stride = width * 4;
			var pixels = new byte[height * stride];
			for (int y=0; y<height; y++)
			{
				for (int x=0; x<width; x++)
				{
					float v = normalized[z,y,x];
					int g = (int)(Math.Max(0f, Math.Min(1f, v)) * 255f);
					byte r = (byte)g, gg = (byte)g, b = (byte)g, a = 255;
					if (OverlayCheckbox != null && OverlayCheckbox.IsChecked == true && mask != null && mask[z,y,x])
					{
						// overlay red alpha 200
						int alpha = 200;
						r = (byte)((alpha * 255 + (255 - alpha) * r) / 255);
						gg = (byte)((alpha * 0 + (255 - alpha) * gg) / 255);
						b = (byte)((alpha * 0 + (255 - alpha) * b) / 255);
					}
					int idx = y * stride + x * 4;
					pixels[idx + 0] = b; // B
					pixels[idx + 1] = gg; // G
					pixels[idx + 2] = r; // R
					pixels[idx + 3] = a; // A
				}
			}

			var wb = new System.Windows.Media.Imaging.WriteableBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
			wb.WritePixels(new Int32Rect(0,0,width,height), pixels, stride, 0);
			SliceImage.Source = wb;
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

						// Instancier HUProcessor automatiquement (backend)
						try
						{
                  _huProcessor = new HUProcessor(volume, useMedian3D: true);
                  // ne pas precalculer; UpdateSliceDisplay utilisera les valeurs UI dynamiquement
					_normalizedVolume = null;
					// configurer le slider de slice
                    if (SliceSlider != null)
					{
						// default plane Axial
						SliceSlider.Minimum = 0;
						SliceSlider.Maximum = Math.Max(0, volume.Depth - 1);
						SliceSlider.Value = volume.Depth / 2;
					}
						}
						catch (Exception ex)
						{
							// Si problème, on garde null et on continue avec volume brut
							_huProcessor = null;
						}

						// Sauvegarder chemin pour sorties debug
						_lastLoadedPath = selectedPath;

						// VISUALISATION 3D (préférence au volume filtré si disponible)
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
					float[,,] sourceData = null;
					if (_huProcessor != null && _huProcessor.FilteredVolume != null)
						sourceData = _huProcessor.FilteredVolume;
					else
						sourceData = volume.VoxelData;
					var points = GeneratePointCloudFromArray(sourceData, volume, threshold);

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

      private List<Point3D> GeneratePointCloudFromArray(float[,,] data, DicomVolume metadata, double threshold)
		{
           var points = new List<Point3D>();
			int samplingRate = 4; // Échantillonnage pour performance

			int depth = data.GetLength(0);
			int height = data.GetLength(1);
			int width = data.GetLength(2);

			for (int z = 0; z < depth; z += samplingRate)
			{
				for (int y = 0; y < height; y += samplingRate)
				{
					for (int x = 0; x < width; x += samplingRate)
					{
						float intensity = data[z, y, x];

						if (intensity > threshold)
						{
							points.Add(new Point3D(
								x * metadata.PixelSpacing,
								y * metadata.PixelSpacing,
								z * metadata.SliceThickness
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

		private void OnShowVesselMaskClick(object sender, RoutedEventArgs e)
		{
			if (_huProcessor == null || _huProcessor.FilteredVolume == null)
			{
				MessageBox.Show("Aucun traitement disponible. Chargez d'abord un volume et attendez la fin du traitement.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
				return;
			}

			// Trouver la slice la plus vasculaire
			int bestZ = 0, bestCount = 0;
			var mask = _huProcessor.VesselMask;
			for (int z = 0; z < mask.GetLength(0); z++)
			{
				int c = 0;
				for (int y = 0; y < mask.GetLength(1); y++)
					for (int x = 0; x < mask.GetLength(2); x++)
						if (mask[z, y, x]) c++;
				if (c > bestCount) { bestCount = c; bestZ = z; }
			}

			// Appliquer vascular windowing (normalisé)
			var normalized = _huProcessor.ApplyVascularWindowing();

            // Sauvegarder images dans le dossier 'dataset' si présent dans l'arborescence du projet,
			// sinon dans le dossier patient si connu, sinon dossier courant
			string outDir = FindDatasetFolder() ?? _lastLoadedPath ?? Environment.CurrentDirectory;
			try
			{
				string normPath = System.IO.Path.Combine(outDir, "photo_norm.png");
				string overlayPath = System.IO.Path.Combine(outDir, "photo_overlay.png");
				SaveSliceAsPng(normalized, bestZ, normPath);
             SaveSliceOverlay(mask, normalized, bestZ, overlayPath);
				MessageBox.Show($"Images sauvegardées:\n{normPath}\n{overlayPath}", "Terminé", MessageBoxButton.OK, MessageBoxImage.Information);
			}
			catch (Exception ex)
			{
				MessageBox.Show("Erreur lors de la sauvegarde des images: " + ex.Message, "Erreur", MessageBoxButton.OK, MessageBoxImage.Error);
			}
		}

		/// <summary>
		/// Cherche un dossier nommé "dataset" en remontant depuis le répertoire d'exécution
		/// ou dans le dossier Documents\DeepBridge. Retourne null si non trouvé.
		/// </summary>
		private string FindDatasetFolder()
		{
			try
			{
				string dir = AppDomain.CurrentDomain.BaseDirectory;
				var current = new DirectoryInfo(dir);
				for (int i = 0; i < 8 && current != null; i++)
				{
					string candidate = Path.Combine(current.FullName, "dataset");
					if (Directory.Exists(candidate))
						return candidate;
					current = current.Parent;
				}

				// Fallback: common location under Documents\DeepBridge\dataset
				string docsCandidate = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DeepBridge", "dataset");
				if (Directory.Exists(docsCandidate))
					return docsCandidate;
				return null;
			}
			catch
			{
				return null;
			}
		}

		private void SaveSliceAsPng(float[,,] vol, int z, string path)
		{
			int h = vol.GetLength(1), w = vol.GetLength(2);
			using (var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
			{
				for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
				{
					float v = vol[z, y, x]; // 0..1
					int g = (int)(Math.Max(0f, Math.Min(1f, v)) * 255f);
					var c = System.Drawing.Color.FromArgb(g, g, g);
					bmp.SetPixel(x, y, c);
				}
				bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
			}
		}

		private void SaveSliceOverlay(bool[,,] mask, float[,,] normalized, int z, string path)
		{
			int h = mask.GetLength(1), w = mask.GetLength(2);
			using (var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
			{
				for (int y = 0; y < h; y++)
				for (int x = 0; x < w; x++)
				{
					float v = normalized[z, y, x];
					int g = (int)(Math.Max(0f, Math.Min(1f, v)) * 255f);
					var baseColor = System.Drawing.Color.FromArgb(g, g, g);
					if (mask[z, y, x])
					{
						// overlay rouge semi-transparent
						var overlay = System.Drawing.Color.FromArgb(200, 255, 0, 0);
						int r = (overlay.R * overlay.A + baseColor.R * (255 - overlay.A)) / 255;
						int gr = (overlay.G * overlay.A + baseColor.G * (255 - overlay.A)) / 255;
						int b = (overlay.B * overlay.A + baseColor.B * (255 - overlay.A)) / 255;
						bmp.SetPixel(x, y, System.Drawing.Color.FromArgb(r, gr, b));
					}
					else
					{
						bmp.SetPixel(x, y, baseColor);
					}
				}
				bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
			}
		}
	}
}