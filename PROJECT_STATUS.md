# 📋 DeepBridge — État du Projet (Mise à Jour)

> Dernière analyse : **6 avril 2026**  
> Projet : **Visualisation DICOM 3D — Innovation MIAGE MBDS**  
> Équipe : Jaafar · Hiba · Salma · Hiba

---

## 🏗️ Architecture Générale

Le projet est une **application WPF .NET** découpée en **3 projets** :

| Projet | Technologie | Rôle |
|---|---|---|
| `DeepBridge` | WPF (.NET Framework 4.7.2) | Interface graphique principale |
| `DeepBridge.Core` | .NET Framework 4.7.2 | Chargement DICOM, modèles, services |
| `DeepBridge.Processing` | .NET 10.0 | Traitement avancé du signal (filtres, masques) |

> [!WARNING]
> **Problème de compatibilité connu :** `DeepBridge.Processing` cible `.NET 10.0` tandis que `DeepBridge.Core` cible `.NET Framework 4.7.2`. Ces deux TFM sont **incompatibles**. `DeepBridge.Processing` ne peut pas référencer directement `DeepBridge.Core`. Voir la section "Problèmes ouverts".

---

## ✅ Ce qui est Implémenté

### MODULE A — `DeepBridge.Core` (Chargement & Données)

#### Modèles (`DeepBridge.Core/Models/`)

- **`DicomVolume.cs`** — Modèle principal du volume 3D :
  - Métadonnées patient : `PatientID`, `PatientAge`, `PatientSex`, `StudyDate`, `Modality`
  - Paramètres d'acquisition : `KVP`, `RescaleSlope`, `RescaleIntercept`
  - Géométrie réelle : `PixelSpacing`, `SliceThickness` (espacement Z mesuré physiquement)
  - Données brutes : `float[Z, Y, X] VoxelData`
  - Propriétés calculées : `Depth`, `Height`, `Width`

- **`ScanReport.cs`** — Modèle du rapport QA :
  - Métadonnées complètes du scan
  - Flags qualité : `IsComplete`, `SpacingConsistent`
  - Stats HU : `AverageHU`, `StandardDeviationHU`
  - Logs séparés : `Errors` (bloquants) et `Warnings` (informatifs)
  - Propriété calculée : `Status` → `"OK"` ou `"Problème"`

#### Services (`DeepBridge.Core/Services/`)

- **`DicomLoader.cs`** — Chargement complet d'un dossier DICOM :
  - ✅ Scan récursif de tous les fichiers du dossier
  - ✅ Chargement parallèle (`Parallel.ForEach`) avec double tentative (byte stream fallback)
  - ✅ Filtrage non-images : exclut `SR`, `PR`, `KO`, `REG` (Structured Reports, etc.)
  - ✅ Filtrage scouts/localizers : exclut les topogrammes via `SeriesDescription` et `ImageType`
  - ✅ Regroupement par série (`SeriesInstanceUID`) → sélection automatique de la série principale
  - ✅ Tri physique par axe Z (`ImagePositionPatient[2]`)
  - ✅ Calcul de l'espacement Z réel (moyenne des 10 premières gaps)
  - ✅ Conversion HU : `HU = (PixelValue × RescaleSlope) + RescaleIntercept` (parallèle)
  - ✅ Détection des trous (gap > 1.5× espacement moyen → alerte QA)
  - Retourne un **tuple** `(DicomVolume Volume, List<string> Errors)`

- **`HUProcessor.cs`** (dans Core) — Traitement du volume HU :
  - ✅ Clamp HU dans `[-1024, 3071]` (parallèle)
  - ✅ Filtre **Médian 3D 3×3×3** (parallèle)
  - ✅ Filtre **Gaussien 3D séparable** 3×3×3 avec noyau `[1,2,1]`
  - ✅ Masque vasculaire `bool[Z,Y,X]` — voxels dans `[minHU, maxHU]` (défaut 150–350 HU = sang+contraste)
  - ✅ **`ApplyVascularWindowing()`** — clip `[-100, +500]` puis normalisation `[0, 1]`
  - ✅ Seuils `MinHU`/`MaxHU` configurables via constructeur
  - Propriétés publiques : `FilteredVolume`, `VesselMask`, `MinHU`, `MaxHU`

- **`QAReportService.cs`** — Rapport qualité :
  - ✅ Génération du rapport JSON individuel (`qa_report.json` dans le dossier patient)
  - ✅ Mise à jour du CSV global (`global_status_report.csv`) avec : date, PatientID, nb coupes, statut, erreurs
  - ✅ Calcul statistique rapide de l'`AverageHU` (échantillonnage centre du volume)
  - Utilise `Newtonsoft.Json` pour la sérialisation

- **`VolumeRenderer.cs`** — Génération de points pour visualisation :
  - ✅ `GenerateVolumePoints()` — extraction parallèle des voxels > 100 HU avec facteur d'échantillonnage
  - ✅ `GetVolumeStats()` — calcul parallèle de `(Min, Max, Average)` HU sur tout le volume

---

### MODULE B — `DeepBridge.Processing` (Traitement Avancé)

> Version étendue et autonome du `HUProcessor`, ciblant `.NET 10.0`.

- **`HUProcessor.cs`** (version Processing, 408 lignes) :
  - Toutes les fonctionnalités du Core +
  - ✅ **3 méthodes de réduction de bruit** (méthodes statiques comparables) :
    - `ApplyGaussianFilter(volume, sigma)` — gaussien séparable, sigma et rayon configurables
    - `ApplyMedianFilter3D(volume, kernelSize)` — médian 3D, taille de noyau configurable
    - `ApplyAnisotropicDiffusion(volume, iterations, kappa)` — **Diffusion Anisotropique Perona-Malik** (préserve les bords vasculaires, plus lente mais meilleure qualité)

---

### MODULE C — `DeepBridge` (Interface WPF)

- **`MainWindow.xaml`** — Interface 1400×800, deux colonnes :
  - **Colonne gauche** (panneau de contrôle, 300px) :
    - Bouton chargement DICOM (folder dialog)
    - ProgressBar de chargement
    - Rapport QA scrollable
    - Bouton "Voir les détails des erreurs" (conditionnel)
    - Slider seuil HU (−1000 à +2000)
    - Contrôles vasculaires : checkboxes filtre, sliders min/max HU, bouton masque
    - Preset tissus : ComboBox (Air / Graisse / Tissu mou / Sang+Contraste / Os)
    - Contrôles Slicing : plan (Axial/Sagittal/Coronal), slider coupe, checkbox overlay 3D
  - **Colonne droite** :
    - `HelixViewport3D` (HelixToolkit.Wpf) — vue 3D dark avec axes et viewcube
    - Panneau slicing 2D en bas : **3 coupes côte à côte** 🔵Axiale · 🔴Sagittale · 🟢Coronale

- **`MainWindow.xaml.cs`** (615 lignes) — Logique complète :
  - ✅ Chargement async DICOM avec affichage rapport QA
  - ✅ Séparation `DEBUG:` / `INFO:` / erreurs QA réelles
  - ✅ Génération nuage de points 3D avec seuil HU ajustable (sampling ×4)
  - ✅ Re-rendu 3D dynamique au changement de seuil
  - ✅ **Overlay de coupe 3D** : plan texturé Axial/Sagittal/Coronal superposé au nuage de points
  - ✅ **3 vues 2D indépendantes** avec sliders (Axial, Sagittal, Coronal)
  - ✅ Affichage masque vasculaire (dialog avec stats : nb voxels, ratio %)
  - ✅ Presets de tissu (met à jour les sliders min/max HU automatiquement)
  - ✅ Windowing standard : `center=40 HU`, `width=400 HU` pour l'affichage 2D en niveaux de gris

---

## 📂 Structure des Fichiers

```
projets-d-innovation-deep-bridge-jaafar-hiba-salma-hiba/
├── DeepBridge/                          ← Projet WPF (UI)
│   ├── MainWindow.xaml                  ✅ UI complète
│   ├── MainWindow.xaml.cs               ✅ Logique (615 lignes)
│   └── DeepBridge.csproj
│
├── DeepBridge.Core/                     ← Bibliothèque Core
│   ├── Models/
│   │   ├── DicomVolume.cs               ✅ Modèle volume
│   │   └── ScanReports.cs               ✅ Modèle rapport QA
│   ├── Services/
│   │   ├── DicomLoader.cs               ✅ Chargement (240 lignes)
│   │   ├── HUProcessor.cs               ✅ Traitement HU (202 lignes)
│   │   ├── QAReportService.cs           ✅ Rapports JSON/CSV (85 lignes)
│   │   └── VolumeRenderer.cs            ✅ Points 3D + stats (119 lignes)
│   └── DeepBridge.Core.csproj
│
├── DeepBridge.Processing/               ← Traitement avancé (.NET 10)
│   ├── HUProcessor.cs                   ✅ + 3 filtres avancés (408 lignes)
│   ├── compare_denoising.py             (script Python de comparaison)
│   ├── preprocessing.py                 (script Python prétraitement)
│   └── README.md                        ✅ Documentation du module
│
├── DeepBridge_Project.slnx             ← Solution Visual Studio
├── README.md                            ✅ Documentation Module A
├── TECHNICAL_DOCS.md                    ⚠️ Fichier vide (à remplir)
└── fix_both_files.ps1                   (script PowerShell de correction)
```

---

## ⚠️ Problèmes Ouverts

| # | Problème | Sévérité | Solution proposée |
|---|---|---|---|
| 1 | **Incompatibilité TFM** : `DeepBridge.Processing` (.NET 10) ≠ `DeepBridge.Core` (.NET 4.7.2) | 🔴 Bloquant | Migrer `DeepBridge.Core` vers `netstandard2.0` ou `net6.0+` |
| 2 | `HUProcessor` dupliqué entre Core et Processing | 🟡 Technique | Factoriser dans une lib partagée `netstandard2.0` |
| 3 | `TECHNICAL_DOCS.md` est vide | 🟡 Documentation | À rédiger |
| 4 | `MainWindow.xaml` doublon à la racine du dépôt | 🟢 Mineur | Supprimer le fichier résidu |
| 5 | Scripts Python non intégrés à l'UI | 🟡 Fonctionnel | À décider : standalone ou via API Python ? |

---

## 🚧 Ce qui Reste à Faire

- [ ] **Segmentation 3D** — Utiliser le `VesselMask` pour un rendu de surface (Marching Cubes)
- [ ] **Intégration des filtres avancés** de `DeepBridge.Processing` dans l'UI WPF
- [ ] **Comparaison des filtres** — Vue côte à côte des 3 méthodes de débruitage
- [ ] **Tests unitaires** — MSTest ou xUnit pour `DicomLoader`, `HUProcessor`, `QAReportService`
- [ ] **Export** — Sauvegarder une coupe 2D en PNG ou exporter le masque vasculaire
- [ ] **Remplir `TECHNICAL_DOCS.md`**
- [ ] **Résoudre la compatibilité TFM** — Migrer Core vers `netstandard2.0`

---

## 📦 Dépendances Clés

| Package | Projet | Usage |
|---|---|---|
| `fo-dicom` (FellowOakDicom) | DeepBridge.Core | Parsing fichiers DICOM |
| `HelixToolkit.Wpf` | DeepBridge | Visualisation 3D interactive |
| `Newtonsoft.Json` | DeepBridge.Core | Sérialisation JSON des rapports QA |

---

*Généré automatiquement par analyse du code source — 6 avril 2026*
