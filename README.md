# DeepBridge AI

DeepBridge AI is a C#/.NET desktop application for the automated detection and quantification of carotid artery stenosis from CT DICOM scans. The pipeline combines classical image processing (Frangi vesselness filter, calcification thresholding) with a deep learning segmentation model (nnU-Net v2) to produce a binary vessel mask, calcification overlay, and a NASCET stenosis percentage per patient. All results are exported as a structured JSON report for clinical review.

---

## Project Status

| Feature | Status | Owner |
|---|---|---|
| DICOM loading + HU volume extraction | ✅ Done | Person A |
| Isotropic resampling | ✅ Done | Person B |
| Frangi filter 3D → vessel mask | ✅ Done | Person C |
| 3D point cloud (OpenTK): bone + carotids | ✅ Done | Person A |
| Three 2D slice views (Axial / Sagittal / Coronal) | ✅ Done | Person A |
| CalcificationDetector.cs (400 HU, BFS 3D) | ✅ Done | Person C |
| CalcificationVisualizer.cs (yellow 2D overlay) | ✅ Done | Person C |
| UI: yellow OpenTK points + calcification button + HU slider | ✅ Done | Person A |
| PlaqueDetector.cs + StenosisQuantifier.cs (classical baseline) | ✅ Done | Person B |
| xUnit / MSTest suite (DicomLoader, VolumeRenderer, Frangi, Plaque, Stenosis) | ✅ Done | Person A |
| NIfTI export (50 patients, labels 0-4) | ✅ Done | Person B |
| Patient annotation (NIfTI, semi-manual) | 🔄 In Progress | Person D |
| validate_nnunet_dataset.py | ✅ Done | Person A |
| nnU-Net v2 training (cloud GPU) | ⏳ Waiting (blocked on annotations) | Person C |
| ONNX export (export_onnx.py) | ⏳ Waiting (blocked on training) | Person C |
| InferenceEngine.cs skeleton | ✅ Done | Person A |
| Hybrid pipeline: AI first, Frangi fallback | 🔲 Not started | Person A |
| NASCET stenosis % (centerline + Dijkstra) | 🔲 Not started | Person B |
| Clinical grading (NASCET thresholds in C#) | 🔲 Not started | Person B |
| Per-patient JSON report | 🔲 Not started | Person A |
| Validation dashboard: AI vs manual annotations | 🔲 Not started | Person D |
| Extended xUnit tests for AI outputs | 🔲 Not started | Person A |

---

## Architecture

```
DICOM folder
    │
    ▼
DicomLoader (fo-dicom)
    │  float[Z,Y,X] raw HU volume
    ▼
Isotropic Resampling (SimpleITK)
    │
    ├──► CalcificationDetector  ──► calcMask bool[Z,Y,X]
    │    (≥400 HU, raw volume)         │
    │                                  │
    ├──► VesselnessProcessor           │
    │    (Frangi, 150-350 HU)          │
    │         │                        │
    │         ▼                        ▼
    │    vesselMask bool[Z,Y,X]    CalcificationVisualizer
    │         │                    (yellow 2D overlay)
    │         │
    └──► InferenceEngine (nnU-Net ONNX) ──► if null: fallback to Frangi
              │
              ▼
         AI vessel mask bool[Z,Y,X]
              │
              ▼
         StenosisQuantifier
         (centerline + NASCET %)
              │
              ▼
         Clinical grading
         (Normal / Mild / Moderate / Severe / Occlusion)
              │
              ▼
         JSON report per patient
```

---

## Tech Stack

| Month 1 — C#/.NET | Month 2 — Python / AI |
|---|---|
| C# / .NET 9.0, WPF (XAML) | Python 3.10 |
| fo-dicom 5.1.3 | nnU-Net v2 |
| SimpleITK | PyTorch |
| MathNet.Numerics 5.0 | ONNX / onnxruntime |
| OpenCvSharp4 | nibabel, numpy |
| HelixToolkit (3D) | |
| Microsoft.ML.OnnxRuntime 1.19 | |
| MSTest / xUnit | |

---

## How to Run

### Prerequisites

- .NET 9.0 SDK
- Visual Studio 2022 or Rider (with WPF support)

### Run the application

```bash
# From the solution root
cd DeepBridge
dotnet run --project DeepBridge/DeepBridge.csproj
```

### Run the test suite

```bash
dotnet test DeepBridge.Tests/DeepBridge.Tests.csproj --verbosity normal
```

Or use the convenience script at the repo root:

```powershell
.\Run-Tests.ps1
```

### Validate the nnU-Net dataset

```bash
pip install nibabel numpy
python scripts/validate_nnunet_dataset.py ./nnUNet_raw/Dataset001_Carotids
```

### Export trained model to ONNX (after training)

```bash
pip install torch onnx onnxruntime nnunetv2
python scripts/export_onnx.py <nnunet_output_folder> ./models/deepbridge_carotids.onnx
```

---

## Team

| Person | Role |
|---|---|
| **Person A** | Pipeline lead — DICOM loading, 3D rendering, UI, InferenceEngine, JSON reports |
| **Person B** | Volume processing — resampling, PlaqueDetector, StenosisQuantifier, NASCET |
| **Person C** | Vessel detection — Frangi filter, CalcificationDetector, nnU-Net training, ONNX export |
| **Person D** | Validation — manual annotations (NIfTI), validation dashboard, AI vs ground-truth metrics |

---

## AI Phase Prerequisites

Before nnU-Net training can start, all of the following must be complete:

- [ ] Annotations complete (target: 75 patients — currently ~50 done)
- [ ] `validate_nnunet_dataset.py` passes on the full annotated dataset (exit code 0)
- [ ] Cloud GPU account ready and tested (Colab Pro+ **or** RunPod, minimum 24 GB VRAM)
- [ ] `nnUNet_raw/`, `nnUNet_preprocessed/`, `nnUNet_results/` environment variables set on the training machine
- [ ] `export_onnx.py` tested on a dummy PyTorch model to confirm the script works before real training
- [ ] `InferenceEngine.cs` constants (`INPUT_TENSOR_NAME`, `OUTPUT_TENSOR_NAME`) updated with values printed by `export_onnx.py`
- [ ] Hybrid pipeline wired up: `InferenceEngine.Predict()` returns `null` → fall back to `VesselnessProcessor`

---

## Carotid Labeler (outil de labellisation)

Outil de labellisation semi-automatique rapide pour les artères carotides cervicales et cérébrales sur angioscanner (CT angiography), produisant des masques prêts pour nnU-Net. Construit autour d'une idée simple : la lumière opacifiée par le contraste est brillante, donc un seul clic peut faire croître un vaisseau sur des centaines de coupes au lieu de peindre chacune à la main.

### Pourquoi c'est rapide

Peindre à la main un CTA cervical de 1000 coupes prend environ une journée par patient. Ici, le flux de travail est :

1. Cliquer une fois à l'intérieur de la lumière carotidienne au niveau du cou.
2. Une croissance de région 3D remonte le vaisseau brillant coupe par coupe et s'arrête à l'os.
3. L'annotateur corrige seulement les 10 % difficiles (le siphon à la base du crâne, où l'os et le contraste ont une densité similaire).
4. Exporter un masque NIfTI dont la géométrie correspond exactement au CT.

Validé sur une étude TSA réelle de 1059 coupes : une seule graine (seed) a fait croître un masque carotidien propre sur 240 coupes sans fuite dans l'os.

### Labels

| valeur | nom   | signification            |
|--------|-------|--------------------------|
| 1      | R-CCA | carotide commune droite  |
| 2      | L-CCA | carotide commune gauche  |
| 3      | R-ICA | carotide interne droite  |
| 4      | L-ICA | carotide interne gauche  |

Règle d'inversion latérale du protocole : la DROITE du patient est à GAUCHE de l'écran. La visionneuse affiche ce rappel sur chaque coupe.

### Exécution en local

```bash
cd backend
pip install -r ../requirements.txt
uvicorn app:app --reload --port 8000
```

Ouvrir http://localhost:8000, coller le chemin d'un dossier DICOM (le dossier contenant les fichiers .dcm d'une série), cliquer sur Charger la série.

### Contrôles

| action                  | comment                                |
|-------------------------|-----------------------------------------|
| défiler les coupes      | molette de la souris, ou flèches haut/bas |
| choisir un label        | cliquer sur le label, ou touches 1 à 4  |
| croissance par graine   | mode Graine, cliquer dans le vaisseau   |
| correction manuelle     | mode Pinceau, glisser                   |
| effacer                 | mode Gomme, glisser                     |
| fenêtre / contraste     | curseurs centre et largeur              |
| exporter                | .nii.gz multi-label ou binaire          |

### Ajuster la croissance

La croissance conserve les voxels dans une bande de Hounsfield (HU), par défaut 150 à 450. La lumière opacifiée se situe dans cette bande, l'os est plus dense et est exclu. Si un vaisseau peu contrasté est manqué, augmenter légèrement la borne supérieure. Si la croissance déborde dans l'os, la graine a été placée trop près de l'os ou la borne supérieure est trop élevée.

Pour la carotide interne à la base du crâne (la virgule / siphon à l'intérieur du rocher pétreux), le seuillage seul n'est pas fiable. Utiliser le pinceau à cet endroit, ou ajouter un préfiltre de vesselness de Frangi (voir feuille de route).

### Transmission vers nnU-Net

```
nnUNet_raw/Dataset001_Carotid/
  imagesTr/patient001_0000.nii.gz   <- convertir la série CT une fois avec SimpleITK
  labelsTr/patient001.nii.gz        <- l'export de cet outil
```

Les deux fichiers proviennent de SimpleITK avec un espacement (spacing), une origine et une direction identiques, donc ils s'alignent voxel par voxel.

### Feuille de route : usage interne aujourd'hui, SaaS ensuite

Cet outil tourne aujourd'hui sur une seule machine. Le chemin vers un produit commercialisable conserve le même moteur et le même backend :

Phase 1 (cette version) : un seul utilisateur, en local, une étude à la fois, export de fichiers.

Phase 2 (meilleurs masques) : ajouter un filtre de vesselness de Frangi et une croissance guidée par ligne centrale (centerline) pour que l'ICA à la base du crâne nécessite presque aucun nettoyage manuel. C'est l'avantage qualité différenciant.

Phase 3 (multi-utilisateurs) : ajouter une authentification, une table Postgres pour les études et annotations, une piste d'audit par annotateur, et l'étape de revue qualité du document (l'annotateur soumet, le relecteur approuve ou rejette). Le backend FastAPI reste, on ajoute l'authentification et une base de données.

Phase 4 (SaaS) : stockage objet pour les études, facturation par siège, un modèle projet / dataset pour que chaque client labellise ses propres données. Déployer le même conteneur derrière un répartiteur de charge (load balancer).

Rien de la phase 1 n'est jeté. Le moteur de croissance par graine dans engine.py est la partie pour laquelle les clients paient.

---

## Jaafar Amadiaze — Bilan d'Ingénierie & Réalisations (DONE)

**Rôles d'Ingénierie :** Architecture Système, Pipeline d'Ingestion DICOM/CAB, Traitement d'Images 3D et Optimisation Haute Performance, Contrôle Qualité (QA), Feature Engineering et Structuration du Dataset Clinique.

### Synthèse Exécutive et Objectifs
1. **Ingestion et Reconstruction 3D :** Concevoir le point d'entrée critique du système hospitalier : ingérer des volumes massifs de coupes tomodensitométriques (`.dcm` / archives `.cab`), garantir leur tri spatial anatomique rigoureux selon l'axe physique Z, et reconstruire le volume continu `float[,,]` calibré au millimètre.
2. **Dataset et Feature Engineering :** Structurer les bases cliniques réelles, formaliser le vecteur de 22 variables biomécaniques et cliniques, concevoir le générateur de données d'entraînement (236 patients) et enrichir le format de restitution médicale (JSON et PDF).
3. **Optimisation des Performances :** Optimiser l'ensemble de la chaîne de calcul 3D pour réduire le temps global de traitement et d'édition de compte-rendu de plus de 25 minutes à moins de 10 minutes.

### Bilan d'Optimisation et Métriques de Performance (KPIs)

| Métrique / Étape du Pipeline | Avant Optimisation | Après Optimisation | Facteur de Gain |
| :--- | :---: | :---: | :---: |
| **Ingestion DICOM (+1500 coupes)** | 2 à 4 minutes (fichiers épars) | < 15 secondes (`CabArchiveExtractor`) | x12 plus rapide |
| **Filtrage de Frangi et Hessian 3D** | ~18 minutes (volume complet) | ~6 minutes (Fast-path background skip) | -66% de calcul CPU |
| **Génération Compte-Rendu PDF** | Manuel / Non automatisé | < 1 seconde (`generate_clinical_pdf.py`) | Instantané |
| **Temps Global d'Analyse Patient** | > 25 minutes | < 10 minutes | Réduction > 60% |

### PARTIE 1 : (Ingestion et Pipeline 3D)

#### 1 — Structuration de l'Environnement et Architecture Modulaire
* Conception d'une architecture modulaire d'entreprise découpée en 5 projets .NET 9 / C# :
  * `DeepBridge` : Interface graphique WPF et rendu 3D.
  * `DeepBridge.Core` : Modèles volumétriques, loaders, services de QA et interfaces d'abstraction.
* Intégration des dépendances industrielles : `fo-dicom 5.2.3`, `OpenCvSharp4`, `MathNet.Numerics`, `Newtonsoft.Json`.

#### 2 — Ingestion DICOM et Reconstruction Volumétrique 3D
* Développement du module `DicomLoader` capable de parser des séries tomodensitométriques complètes.
* **Tri spatial physique selon l'axe Z :** Tri strict basé sur le vecteur standard `ImagePositionPatient[2]` (évitant l'écueil critique du tri alphabétique par nom de fichier).
* Assemblage de la matrice volumétrique tridimensionnelle continue C# `float[Z, Y, X]`.

#### 3 — Calibration Spatiale et Spacing Physique
* Extraction des métadonnées de géométrie spatiale :
  * `SliceThickness` (épaisseur de tranche en millimètres).
  * `PixelSpacing` (résolution spatiale millimétrique X, Y dans le plan axial).
* Calcul automatique du volume physique élémentaire d'un voxel :
  $$V_{\text{voxel}} = \text{SliceThickness} \times \text{PixelSpacing}^2 \quad (\text{mm}^3)$$

#### 4 — Extraction de Métadonnées et Normalisation Hounsfield
* Application des coefficients d'étalonnage radiologique :
  $$\text{HU} = \text{PixelValue} \times \text{RescaleSlope} + \text{RescaleIntercept}$$
* Sauvegarde structurée des métadonnées dans un fichier JSON associé au volume.

#### 5 — Assurance Qualité Automatisée (QA)
* Implémentation du service `QAReportService` :
  * Détection automatique des ruptures de continuité spatiale (tranches manquantes).
  * Contrôle de l'uniformité de l'espacement sur l'ensemble de la pile de coupes.
  * Validation de la modalité d'imagerie (rejet strict des modalités non conformes hors CT/CTA).
  * Mesure du niveau de bruit de fond (`NoiseLevelSD`) et de la qualité du contraste artériel (`VascularContrastHU`).

### PARTIE 2 : (Dataset, Preprocessing et Feature Engineering)

#### 1 — Structuration de la Base Clinique (clinical_decisions.csv)
* **Fichier :** `data/clinical_decisions.csv`
* Construction de la table clinique de référence synchronisée avec les examens d'imagerie :
  * `patient_id` : Identifiant unique harmonisé avec les rapports JSON.
  * `symptomatic` : Statut neurologique (1 = AIT / AVC, 0 = Asymptomatique).
  * `age`, `sex` ('M' / 'F').
  * `hypertension`, `diabetes`, `smoking` : Comorbidités et facteurs de risque cardiovasculaire.
  * `source_file` : Identifiant de l'étude scanner source.
  * `decision` : Orientation médicale de référence ('surgery', 'medical', 'surveillance').
* Développement du script de synchronisation `scripts/sync_reports_clinical.py` : indexation de 150 dossiers depuis `BaseCarotideAnonymisée.xlsx` et mise à jour in-place sans doublon (36 patients réels synchronisés).

#### 2 — Feature Engineering Standardisé (feature_extractor.py)
* **Fichier :** `scripts/feature_extractor.py`
* Implémentation de la fonction d'extraction invariante garantissant l'ordre strict des 22 caractéristiques d'entrée du modèle IA :
  1. `nascet_left_common`
  2. `nascet_right_common`
  3. `nascet_left_internal`
  4. `nascet_right_internal`
  5. `nascet_max`
  6. `nascet_mean`
  7. `nascet_asymmetry`
  8. `calc_vol_left_mm3`
  9. `calc_vol_right_mm3`
  10. `calc_vol_total_mm3`
  11. `calc_vol_asymmetry`
  12. `calc_density_mean_hu`
  13. `calc_density_max_hu`
  14. `grade_max_encoded` (0=Normal, 1=Mild, 2=Moderate, 3=Severe, 4=Occlusion)
  15. `bilateral_severe` (1 si sténose bilatérale interne >= 70%)
  16. `symptomatic`
  17. `age`
  18. `sex_encoded` (0=F, 1=M)
  19. `hypertension`
  20. `risk_score`
* **Formulation du Score de Risque Cardiovasculaire Intégré :**
  $$\text{RiskScore} = 0.4 \cdot \text{NASCET}_{\max} + 30 \cdot \text{Symptomatique} + 0.01 \cdot V_{\text{plaque}} + 0.2 \cdot \text{Âge} + 5 \cdot \text{HTA}$$
* Fonctions utilitaires `features_to_array` (matrice NumPy float32) et gestion robuste des valeurs manquantes (imputation par défaut à 0.0 sans interruption de processus).

#### 3 — Construction et Augmentation du Dataset d'Entraînement (prepare_dataset.py)
* **Fichier :** `scripts/prepare_dataset.py`
* Fusion des examens réels et application de règles d'experts fondées sur les guidelines internationales (NASCET / ESVS).
* **Augmentation Physique et Statistique :** Génération de 200 profils synthétiques réalistes avec injection de bruit gaussien contrôlé ($\sigma = 5\%$) et encodage supervisé (`0=Surveillance`, `1=Medical`, `2=Surgery`).
* **Livrable Produit :** `data/training_dataset.csv` de 236 patients x 24 colonnes, parfaitement équilibré pour l'entraînement des modèles de Machine Learning.

#### 4 — Système de Restitution, Génération Automatique du Rapport JSON et DTOs Cliniques (ReportGenerator.cs)
* **Fichier :** `DeepBridge.Core/Services/ReportGenerator.cs`
* **Déclenchement Automatique Post-Filtrage :** Dès l'application des filtres et du calcul de sténose dans l'application WPF, un rapport complet et structuré `Report_<PatientID>_<Timestamp>.json` est instantanément généré et enregistré dans `data/reports/`.
* **Contenu Exhaustif du Rapport Généré :**
  1. **Métadonnées d'Examen & Résolution Spatiale :** `PatientID`, `source_study_name`, `GeneratedAt`, `SliceThicknessMm`, `PixelSpacingMm`.
  2. **Quantification Bilatérale NASCET & Segments Anatomiques (`StenosisFindings`) :** Mesures détaillées pour chaque branche avec distinction anatomique explicite (`Side`: "Left" / "Right", `Segment`: "Internal" / "External", `StenosisPercent`, `MinimumDiameterMm`, `ReferenceDiameterMm`, `Grade`).
  3. **Caractérisation Volumétrique & Densitométrique Péri-vasculaire de la Plaque :** `CalcifiedVolumeMm3`, `SoftPlaqueVolumeMm3`, `FibrousVolumeMm3`, `TotalPlaqueVolumeMm3`, `MeanPlaqueHu`, `MaxPlaqueHu`.
  4. **Profil Clinique Intégré du Patient (`ClinicalProfile`) :** `Age`, `Sex`, `IsSymptomatic`, `Hypertension`, `CalculatedRiskScore` (chargés directement depuis la base clinique pour éviter les âges à 0 dus à l'anonymisation DICOM).
  5. **Contrôle Qualité de l'Imagerie (`ImageQuality`) :** `VascularContrastHU`, `ContrastQuality`, `NoiseLevelSD`, `SpacingConsistent`, `IsComplete`.
  6. **Aide Décisionnelle & Conformité Réglementaire :** `derived_decision`, `clinical_prediction` (probabilités Surgery / Medical / Surveillance par modèle ONNX 20 features).
  7. **Évaluation Pronostique du Risque Chirurgical J30 (`surgical_risk_assessment`) :** Taux de succès sans complication, risque global à 30 jours, décomposition neurologique et cardiaque, et statut de sur-risque opératoire issu du modèle ONNX BaseCarotide.
  8. **Présence obligatoire du Disclaimer Médical Réglementaire SaMD :**
     > *"This prediction is a decision support tool only. Clinical judgment of a qualified physician is required before any treatment decision."*

* **Structure de Restitution Type Produite :**
```json
{
  "PatientID": "0351543316",
  "source_study_name": "SF103E8_10.241.3.232_20210127113655210_CT",
  "generated_report_file": "Report_0351543316_20260822_233933.json",
  "GeneratedAt": "2026-08-22T23:39:33.8450561+01:00",
  "UsedAIPipeline": false,
  "SliceThicknessMm": 0.625,
  "PixelSpacingMm": 0.480469,
  "StenosisFindings": [
    {
      "Side": "Left",
      "Segment": "Internal",
      "StenosisPercent": 89.14,
      "MinimumDiameterMm": 1.51,
      "ReferenceDiameterMm": 13.94,
      "Grade": "Severe",
      "CalcifiedVolumeMm3": 175.5,
      "SoftPlaqueVolumeMm3": 107.0,
      "FibrousVolumeMm3": 80.2,
      "TotalPlaqueVolumeMm3": 362.7,
      "MeanPlaqueHu": 382.9,
      "MaxPlaqueHu": 806.6
    },
    {
      "Side": "Right",
      "Segment": "Internal",
      "StenosisPercent": 85.94,
      "MinimumDiameterMm": 2.65,
      "ReferenceDiameterMm": 18.89,
      "Grade": "Severe",
      "CalcifiedVolumeMm3": 169.7,
      "SoftPlaqueVolumeMm3": 103.1,
      "FibrousVolumeMm3": 77.3,
      "TotalPlaqueVolumeMm3": 350.1,
      "MeanPlaqueHu": 374.9,
      "MaxPlaqueHu": 793.8
    }
  ],
  "derived_decision": "surgery",
  "clinical_prediction": null,
  "clinical_prediction_unavailable_reason": "Clinical predictor model is not available yet. No prediction generated.",
  "ClinicalProfile": {
    "Age": 69,
    "Sex": "M",
    "IsSymptomatic": false,
    "Hypertension": true,
    "Diabetes": false,
    "Smoking": false,
    "CalculatedRiskScore": "Moderate"
  },
  "ImageQuality": {
    "VascularContrastHU": 335.4,
    "ContrastQuality": "Optimal",
    "NoiseLevelSD": 14.8,
    "SliceThicknessMm": 0.625,
    "SpacingConsistent": true,
    "IsComplete": true
  },
  "disclaimer": "This prediction is a decision support tool only. Clinical judgment of a qualified physician is required before any treatment decision."
}
```

### PARTIE 3 : OPTIMISATIONS ALGORITHMIQUES ET INNOVATIONS 3D

#### 1 — Décompresseur d'Archives CAB Haute Vitesse (CabArchiveExtractor.cs)
* Intégration de l'extraction native Microsoft Cabinet (`.cab`) permettant le dépaquetage en flux continu de séries de plus de 1500 coupes DICOM en moins de 15 secondes.

#### 2 — Accélération du Pipeline et Réduction du Temps de Calcul (> 25 min vers < 10 min)
* **Fast-Path Background Skipping dans le Filtre de Frangi :**
  * Élimination immédiate des voxels d'air/fond ($c \le 10^{-5}$) dans `FrangiFilter.cs`.
  * Évite le calcul lourd des dérivées secondes et de la décomposition spectrale 3x3 par méthode trigonométrique de Cardano sur les régions hors-intérêt (gain de plus de 60% du temps CPU).
* **Nettoyage Anatomique par ROI (Région d'Intérêt Cervicale) :**
  * Élagage automatique des 15% inférieurs (artéfacts de la crosse aortique) et 15% supérieurs (base du crâne).
  * Réduction de l'espace de calcul 3D aux seules structures cervicales pertinentes.
* **Analyse de Connexité 3D (3D Connected Components) :**
  * Algorithme de parcours BFS 3D en 26-connectivité (`KeepLargestComponents`) pour éliminer 100% des îlots de bruit épars et ne conserver que les deux axes carotidiens.

#### 3 — Distinction Anatomique ICA/ECA & Caractérisation Péri-vasculaire de Plaque
* **Distinction Anatomique Carotide Interne (ICA) vs Carotide Externe (ECA) :**
  * Implémentation dans `CenterlineExtractor.cs` et `StenosisQuantifier.cs` de la détection multi-branches à la bifurcation (jusqu'à 4 axes carotidiens).
  * **Classification Spatiale 3D :**
    * *Extension Crânienne (Axe Z max)* : la branche montant le plus haut vers la base du crâne (canal carotidien) est classifiée en **Carotide Interne (`Segment = "Internal"`)**.
    * *Position Antéro-Postérieure (Axe Y)* : la carotide interne est plus postérieure/dorsale, tandis que la carotide externe est antérieure/ventrale (`Segment = "External"`).
  * Priorisation de l'ICA pour la décision thérapeutique chirurgicale (`surgery` / `medical`), conformément aux recommandations internationales NASCET/ESVS.
* **Calcul Péri-vasculaire et Exclusion des Structures Osseuses :**
  * Restreinte du calcul densitométrique à la **paroi péri-vasculaire immédiate** (+2,5 mm autour de la lumière artérielle).
  * Élimination stricte de 100% des structures osseuses (vertèbres cervicales C1-C7, mandibule, crâne), garantissant des volumes de plaque physiologiques réels (50 à 400 mm³ au lieu d'artéfacts osseux).
* **Classification Tissulaire Multidensitométrique Hounsfield (HU) :**
  * Lipidique / Molle (Instable / Haut risque) : < 50 HU
  * Fibreuse (Intermédiaire) : 50 - 130 HU
  * Calcifiée (Dense / Rigide) : > 130 HU
* **Quantification NASCET Complète :** Calcul du diamètre résiduel minimal ($D_{\min}$), diamètre de référence sain ($D_{\text{ref}}$), pourcentage de sténose, et grade clinique (Normal, Mild, Moderate, Severe, Occlusion) par segment.

#### 4 — Générateur de Compte-Rendu Médical PDF Clinique (generate_clinical_pdf.py)
* Conception d'un moteur de rendu PDF clinique de qualité hospitalière via ReportLab structuré en 4 sections exhaustives :
  * **Section 1 (Quantification NASCET & Lumière Artérielle)** : Affichage dynamique et détaillé par vaisseau et segment (`Gauche • Interne (ICA)`, `Droite • Interne (ICA)`, `Externe (ECA)`), pourcentages NASCET et diamètres résiduels.
  * **Section 2 (Composition & Densitométrie de la Plaque)** : Répartition volumétrique en mm³ et pourcentages relatifs des composantes lipidique/molle (< 50 HU), fibreuse (50-130 HU) et calcifiée (> 130 HU) avec détection des plaques instables.
  * **Section 3 (Orientation Décisionnelle Comparative : Règles Cliniques vs Modèle IA ONNX 20 Features)** : Double validation croisée comparant la recommandation standard NASCET/ESVS avec la prédiction du modèle IA multimodal (Random Forest / XGBoost, 20 biomarqueurs, probabilités Surgery / Medical / Surveillance).
  * **Section 4 (Évaluation du Risque de Complication & Succès Opératoire — BaseCarotide J30) [NOUVEAU MODÈLE IA]** :
    * **Modèle IA Supervisé Calibré (`surgical_risk_predictor.onnx`)** : Entraîné sur les 658 patients réels de la cohorte hospitalière **BaseCarotide** avec suivi des complications à J30 (`Compliq_30j`).
    * **Taux de Succès sans Complication** : Estimation personnalisée du taux de réussite d'une intervention carotidienne (endartériectomie / stenting) pour conforter l'indication chirurgicale.
    * ** Détection du Sur-risque Opératoire** : Identification automatique des profils fragiles (ex : grand âge 88-91 ans, antécédents cardiovasculaires) où le risque opératoire dépasse le seuil acceptable (seuil critique de 6% pour les symptomatiques, 3% pour les asymptomatiques).
    * **Décomposition Pronostique Détaillée** : Ventilation du risque de complication à 30 jours entre **Risque Neurologique** (AVC / nerf crânien) et **Risque Cardiaque** (Infarctus / troubles du rythme).
    * **Synthèse Décisionnelle Harmonisatrice** : Conclusion médicale explicite réorientant vers un traitement médical optimal ou discussion en concertation pluridisciplinaire (RCP) en cas de sur-risque.
* Déclenchement automatique et instantané lors du traitement dans l'application WPF.

![Compte-Rendu Médical PDF Clinique Complet](docs/images/clinical_report_sample.png)

![Zoom Synthèse Décisionnelle et Balance Bénéfice/Risque](docs/images/clinical_report_synthesis.png)

#### 5 — Tests Unitaires Écrits et Validés (47 / 47 tests passants — 100%)
* **`DicomLoaderTests.cs` :**
  * Validation du comportement face à un répertoire inexistant (`LoadFullVolume_DirectoryDoesNotExist_ThrowsException`).
  * Validation du comportement face à un répertoire vide (`LoadFullVolume_EmptyDirectory_ThrowsException`).
  * Validation du filtrage des fichiers invalides ou non-DICOM (`LoadFullVolume_InvalidFiles_AreIgnored`).
* **`StenosisQuantifierTests.cs` :**
  * Validation de la distinction ICA vs ECA à la bifurcation (`Stenosis_Bifurcation_DistinguishesInternalAndExternal`).
  * Validation des sténoses calibrées, séparations bilatérales et occlusions complètes.
* **`VolumeRendererTests.cs` :**
  * Validation de l'extraction de points tridimensionnels au-dessus du seuil (`GenerateVolumePoints_ValidVolume_ReturnsPointsOverThreshold`).
  * Validation du calcul des statistiques globales de densité volumétrique (`GetVolumeStats_ValidVolume_ReturnsCorrectStats` : Min, Max, Moyenne).
* **`SurgicalRiskPredictorTests.cs` :**
  * Validation de l'inférence ONNX du modèle de risque chirurgical J30 et de l'aide décisionnelle multimodale.
  * Validation des seuils de sur-risque et de succès sans complication.
  * Validation de l'inclusion systématique du disclaimer réglementaire SaMD.

---

### Synthèse des Livrables Techniques

| Composant | Description Technique | Fichiers Clés |
| :--- | :--- | :--- |
| **Ingestion 3D et CAB** | Loader DICOM spatialisé par position Z, décompresseur d'archives CAB | `DeepBridge.Core/Services/DicomLoader.cs`, `DeepBridge.Core/Services/CabArchiveExtractor.cs` |
| **Filtrage 3D et Frangi** | Accélération Frangi multi-échelles, décomposition spectrale, ROI cervicale | `DeepBridge.Core/Vesselness/FrangiFilter.cs`, `DeepBridge/MainWindow.xaml.cs` |
| **Distinction ICA / ECA & Plaque** | Classification 3D bifurcation (ICA vs ECA), calcul péri-vasculaire strict, volumes mm³ | `DeepBridge.Processing/CenterlineExtractor.cs`, `DeepBridge.Processing/StenosisQuantifier.cs` |
| **Risque Chirurgical IA J30 (ONNX)** | Modèle calibré BaseCarotide (658 patients) : Succès sans complication (2.a) & Sur-risque (2.b) | `DeepBridge.AI/SurgicalRiskPredictor.cs`, `models/surgical_risk_predictor.onnx` |
| **Générateur PDF Clinique 4 Sections** | Compte-rendu médical hospitalier avec quantification, plaque, double décision et risque J30 | `scripts/generate_clinical_pdf.py` |
| **Tests Unitaires ** | Validation DICOM, bifurcation ICA/ECA, quantification NASCET, IA risque | `DeepBridge.Tests/` |

