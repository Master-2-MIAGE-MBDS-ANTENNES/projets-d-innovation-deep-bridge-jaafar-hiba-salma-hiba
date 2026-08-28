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
| Hybrid pipeline: AI first, Frangi fallback | ✅ Done | Person A |
| NASCET stenosis % (centerline + Dijkstra) | ✅ Done | Person B |
| Clinical grading (NASCET thresholds in C#) | ✅ Done | Person B |
| Per-patient JSON report (ReportGenerator.cs) | ✅ Done | Person A |
| Modèle IA Risque Chirurgical J30 (ONNX BaseCarotide) | ✅ Done | Jaafar |
| Modèle IA Décisionnel Clinique (ONNX) | ✅ Done | Équipe |
| Extended tests suite (47 tests unitaires) | ✅ Done | Person A |

---

## Architecture Globale du Système

```
                                 ┌───────────────────────────┐
                                 │   EXAMEN SCANNER PATIENT  │
                                 │  DICOM (.dcm) / CAB (.cab)│
                                 └─────────────┬─────────────┘
                                               │
                                               ▼
                              ┌──────────────────────────────────┐
                              │     INGESTION & PRÉ-TRAITEMENT   │
                              │  • CabArchiveExtractor (< 20s)   │
                              │  • DicomLoader (Tri Z physique)  │
                              │  • Volume 3D HU float[Z, Y, X]   │
                              │  • Quality Assurance (HU, Bruit) │
                              └────────────────┬─────────────────┘
                                               │
                       ┌───────────────────────┴───────────────────────┐
                       ▼                                               ▼
        ┌─────────────────────────────┐                 ┌─────────────────────────────┐
        │  CALCIFICATIONS (≥ 400 HU)  │                 │    SEGMENTATION VASCULAIRE  │
        │  • CalcificationDetector    │                 │   • IA 3D (nnU-Net ONNX)    │
        │  • Composantes 3D & BFS     │                 │     └► Fallback Frangi 3D   │
        └──────────────┬──────────────┘                 │   • Background Skipping     │
                       │                                │   • ROI Cervicale           │
                       │                                └──────────────┬──────────────┘
                       │                                               │
                       │                        ┌──────────────────────┘
                       ▼                        ▼
        ┌─────────────────────────────────────────────────────────────┐
        │       ANALYSE ANATOMIQUE & QUANTIFICATION AVANCÉE           │
        │  • CenterlineExtractor (Lignes centrales 3D)                │
        │  • Distinction Bifurcation : Carotide Interne (ICA) vs ECA  │
        │  • Quantification Sténose NASCET (%) (Dmin, Dref, Grade)   │
        │  • Caractérisation Tissulaire Péri-vasculaire de la Plaque  │
        │    - Lipidique / Molle (< 50 HU)                            │
        │    - Fibreuse (50 - 130 HU)                                 │
        │    - Calcifiée (> 130 HU)                                   │
        └──────────────────────────────┬──────────────────────────────┘
                                       │
                                       ▼
        ┌─────────────────────────────────────────────────────────────┐
        │            DOUBLE MOTEUR D'INTELLIGENCE ARTIFICIELLE        │
        │                                                             │
        │  ┌─────────────────────────────┐ ┌────────────────────────┐ │
        │  │  Aide Décisionnelle ONNX    │ │  Risque Chirurgical    │ │
        │  │  (clinical_predictor.onnx)  │ │  BaseCarotide J30 ONNX │ │
        │  │  • Biomarqueurs cliniques   │ │  • 658 Patients réels  │ │
        │  │  • Chirurgie vs Médical vs  │ │  • Succès sans compliq │ │
        │  │    Surveillance             │ │  • Risque J30          │ │
        │  │  • Confiance & Probabilités │ │  • Neuro & Cardiaque   │ │
        │  │                             │ │  • Alerte Sur-risque   │ │
        │  └─────────────────────────────┘ └────────────────────────┘ │
        └──────────────────────────────┬──────────────────────────────┘
                                       │
                                       ▼
        ┌─────────────────────────────────────────────────────────────┐
        │             RESTITUTION & EXPORT MULTI-SUPPORTS             │
        │                                                             │
        │  ┌──────────────────────┐ ┌────────────────┐ ┌────────────┐ │
        │  │    Application WPF   │ │  Rapport JSON  │ │ Compte-    │ │
        │  │ • Rendu 2D Tri-plans │ │  Standardisé   │ │ Rendu PDF  │ │
        │  │ • Rendu 3D           │ │  (Audit SaMD)  │ │ Hospitalier│ │
        │  │ • Panneau Décisionnel│ │                │ │ 4 Sections │ │
        │  └──────────────────────┘ └────────────────┘ └────────────┘ │
        └─────────────────────────────────────────────────────────────┘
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

## Capacités Techniques et Réalisations du Système DeepBridge

DeepBridge intègre une chaîne de traitement complète allant de l'ingestion de données radiologiques brutes jusqu'à l'aide à la décision thérapeutique et pronostique :

### 1. Ingestion Haute Performance & Reconstruction 3D
* **Support Natif DICOM & Archives CAB :** Décompression en flux continu d'archives tomodensitométriques complètes (`.cab` de +1500 coupes) en **moins de 20 secondes** via `CabArchiveExtractor.cs` (gain x10 vs lecture de fichiers épars).
* **Calibration & Contrôle Qualité (QA) :** Tri spatial physique strict selon l'axe Z (`ImagePositionPatient`), calcul du volume voxel millimétrique, normalisation Hounsfield (HU), et analyse automatique du bruit et du contraste artériel (`QAReportService.cs`).

### 2. Segmentation Hybride & Analyse Morphométrique
* **Filtrage Frangi 3D Accéléré :** Algorithme multi-échelles optimisé par *Fast-path background skipping* et élagage par ROI cervicale, réduisant le temps de calcul de plus de 60% (~6 min).
* **Distinction Anatomique ICA / ECA :** Classification 3D à la bifurcation carotidienne distinguant automatiquement la **Carotide Interne (ICA)** et la **Carotide Externe (ECA)**.
* **Quantification NASCET & Plaque :** Calcul des diamètres résiduels ($D_{\min}, D_{\text{ref}}$), grade de sténose (%) et caractérisation volumétrique péri-vasculaire de la plaque en mm³ selon les densités HU (Lipidique <50 HU, Fibreuse 50-130 HU, Calcifiée >130 HU).

### 3. Double Moteur d'Intelligence Artificielle (ONNX Runtime)
* **Aide Décisionnelle Clinique (`clinical_predictor.onnx`) :** Modèle multimodal exploitant 20 biomarqueurs cliniques et scanographiques pour orienter vers la prise en charge recommandée (*Chirurgie*, *Traitement Médical*, *Surveillance*).
* **Modèle Prédictif du Risque Chirurgical J30 (`surgical_risk_predictor.onnx`) :**
  * Entraîné et calibré (`CalibratedClassifierCV`) sur la cohorte réelle hospitalière **BaseCarotide (658 patients)** avec suivi clinique des complications à 30 jours (`Compliq_30j`).
  * Prédit le **Taux de Succès sans Complication** et le **Risque Global de Complication J30**, avec décomposition du risque neurologique (AVC/nerf) et cardiaque (infarctus/arythmie).
  * Détecte automatiquement les profils en **Sur-risque opératoire** (ex : grand âge 88-91 ans) pour réorienter vers le traitement médical et une concertation collégiale en RCP.
  * Inférence C# ultra-rapide (< 2 ms) intégrée directement dans le pipeline WPF via `Microsoft.ML.OnnxRuntime`.

### 4. Restitution Multi-Supports & Compte-Rendu Médical
* **Interface Graphique Interactive :** Visualisation 2D tri-plans synchronisée, rendu 3D des vaisseaux et plaques, et panneau décisionnel en temps réel.
* **Export JSON Standardisé :** Génération instantanée de rapports complets conformes aux exigences d'audit SaMD (`ReportGenerator.cs`).
* **Compte-Rendu Médical PDF Hospitalier :** Génération automatisée via ReportLab d'un document clinique imprimable en 4 sections avec tableaux et synthèses décisionnelles.

### Synthèse des Livrables Techniques du Projet

| Composant | Description Technique | Fichiers Clés |
| :--- | :--- | :--- |
| **Ingestion 3D et CAB** | Loader DICOM spatialisé par position Z, décompresseur d'archives CAB (< 20s) | `DeepBridge.Core/Services/DicomLoader.cs`, `DeepBridge.Core/Services/CabArchiveExtractor.cs` |
| **Filtrage 3D et Frangi** | Accélération Frangi multi-échelles, décomposition spectrale, ROI cervicale | `DeepBridge.Core/Vesselness/FrangiFilter.cs`, `DeepBridge/MainWindow.xaml.cs` |
| **Distinction ICA / ECA & Plaque** | Classification 3D bifurcation (ICA vs ECA), calcul péri-vasculaire strict, volumes mm³ | `DeepBridge.Processing/CenterlineExtractor.cs`, `DeepBridge.Processing/StenosisQuantifier.cs` |
| **Risque Chirurgical IA J30 (ONNX)** | Modèle calibré BaseCarotide (658 patients) : Succès sans complication & Sur-risque | `DeepBridge.AI/SurgicalRiskPredictor.cs`, `models/surgical_risk_predictor.onnx` |
| **Générateur PDF Clinique 4 Sections** | Compte-rendu médical hospitalier avec quantification, plaque, double décision et risque J30 | `scripts/generate_clinical_pdf.py` |
| **Tests Unitaires** | Validation DICOM, bifurcation ICA/ECA, quantification NASCET, plaque, IA décisionnelle et risque | `DeepBridge.Tests/` |

