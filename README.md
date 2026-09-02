# DeepBridge AI

DeepBridge AI est une solution logicielle biomédicale conçue pour la détection automatisée, la quantification sténotique et l'aide à la décision clinique sur des examens angioscannographiques (CT Angiography - CTA) du cou et des troncs supra-aortiques.

La chaîne de traitement intègre une architecture hybride complète : ingestion haute vitesse de séries DICOM et archives CAB, rehaussement et filtrage géométrique 3D de Frangi, classification anatomique à la bifurcation (ICA vs ECA), quantification NASCET de la sténose, caractérisation tissulaire de la plaque et double moteur d'Intelligence Artificielle (ONNX Runtime) pour l'aide thérapeutique et la prédiction du risque chirurgical à 30 jours (cohorte BaseCarotide).

---

## Project Status

| Feature | Status |
|---|---|
| DICOM loading + HU volume extraction | ✅ Done |
| Ingestion haute vitesse d'archives CAB (< 20s) | ✅ Done |
| Isotropic resampling | ✅ Done |
| Frangi filter 3D → vessel mask (Fast-path background skip) | ✅ Done |
| 3D point cloud (OpenTK): bone + carotids | ✅ Done |
| Three 2D slice views (Axial / Sagittal / Coronal) | ✅ Done |
| CalcificationDetector.cs (400 HU, BFS 3D) | ✅ Done |
| CalcificationVisualizer.cs (yellow 2D overlay) | ✅ Done |
| UI: yellow OpenTK points + calcification button + HU slider | ✅ Done |
| PlaqueDetector.cs + StenosisQuantifier.cs (classical baseline) | ✅ Done |
| Distinction anatomique 3D bifurcation ICA vs ECA | ✅ Done |
| Caractérisation tissulaire de la plaque (Lipidique / Fibreuse / Calcifiée) | ✅ Done |
| NASCET stenosis % (centerline + Dijkstra) | ✅ Done |
| Clinical grading (NASCET thresholds in C#) | ✅ Done |
| Per-patient JSON report (ReportGenerator.cs) | ✅ Done |
| Compte-rendu médical hospitalier PDF 4 sections (ReportLab) | ✅ Done |
| Modèle IA Risque Chirurgical J30 (ONNX BaseCarotide, < 2ms) | ✅ Done |
| Modèle IA Décisionnel Clinique (ONNX multimodal) | ✅ Done |
| Outil Carotid Labeler (FastAPI + Canvas + Region Growing 3D) | ✅ Done |
| NIfTI export (50 patients, labels 0-4) | ✅ Done |
| Patient annotation (NIfTI, semi-manual) | 🔄 In Progress |
| validate_nnunet_dataset.py | ✅ Done |
| nnU-Net v2 training (cloud GPU) | ⏳ Waiting (blocked on annotations) |
| ONNX export (export_onnx.py) | ⏳ Waiting (blocked on training) |
| InferenceEngine.cs skeleton | ✅ Done |
| Hybrid pipeline: AI first, Frangi fallback | ✅ Done |
| Extended tests suite (57 tests unitaires réussis) | ✅ Done |

---

## 🏗️ Architecture Globale du Système

```
                                 ┌───────────────────────────┐
                                 │   EXAMEN SCANNER PATIENT  │
                                 │  DICOM (.dcm) / CAB (.cab)│
                                 └─────────────┬─────────────┘
                                               │
                                               ▼
                               ┌──────────────────────────────────┐
                               │  1. INGESTION & CONTRÔLE QUALITÉ │
                               │  • CabArchiveExtractor (< 20s)   │
                               │  • DicomLoader (Tri Z physique)  │
                               │  • Volume 3D HU float[Z, Y, X]   │
                               │  • QA Automatisé (Bruit, HU)     │
                               └────────────────┬─────────────────┘
                                                │
                                                ▼
                               ┌──────────────────────────────────┐
                               │  2. PRÉTRAITEMENT & WINDOWING    │
                               │  • Rehaussement CLAHE 3D         │
                               │  • Filtrage Médian & Gaussien 3D │
                               │  • Normalisation dynamique [0,1] │
                               └────────────────┬─────────────────┘
                                                │
                       ┌────────────────────────┴────────────────────────┐
                       ▼                                                 ▼
        ┌─────────────────────────────┐                   ┌─────────────────────────────┐
        │  CALCIFICATIONS (≥ 400 HU)  │                   │ 3. FILTRAGE VASCULAIRE 3D   │
        │  • CalcificationDetector    │                   │   • Filtre de Frangi 3D     │
        │  • Composantes 3D & BFS     │                   │     └► Détection tubulaire  │
        │  • Isolation plaques denses │                   │   • Fast Background Skip    │
        └──────────────┬──────────────┘                   │   • Fallback SaMD / IA ONNX │
                       │                                  └──────────────┬──────────────┘
                       │                                                 │
                       │                        ┌────────────────────────┘
                       ▼                        ▼
        ┌───────────────────────────────────────────────────────────────┐
        │   4. ANALYSE ANATOMIQUE, BIFURCATION & QUANTIFICATION NASCET  │
        │  • CenterlineExtractor (Lignes centrales 3D)                  │
        │  • Distinction Bifurcation : Carotide Interne (ICA) vs ECA    │
        │  • Quantification Sténose NASCET (%) (Dmin, Dref, Grade)     │
        │  • Caractérisation Tissulaire Péri-vasculaire de la Plaque    │
        │    - Lipidique (< 50 HU) | Fibreuse (50-130 HU) | Calcifiée   │
        └───────────────────────────────┬───────────────────────────────┘
                                        │
                                        ▼
        ┌───────────────────────────────────────────────────────────────┐
        │        5. DOUBLE MOTEUR D'INTELLIGENCE ARTIFICIELLE           │
        │                                                               │
        │  ┌─────────────────────────────┐ ┌──────────────────────────┐ │
        │  │  Aide Décisionnelle ONNX    │ │  Risque Chirurgical J30  │ │
        │  │  (clinical_predictor.onnx)  │ │  BaseCarotide ONNX       │ │
        │  │  • Biomarqueurs cliniques   │ │  • 658 Patients réels    │ │
        │  │  • Chirurgie vs Médical vs  │ │  • Succès sans compliq   │ │
        │  │    Surveillance             │ │  • Risque J30 & Sur-risk │ │
        │  └─────────────────────────────┘ └──────────────────────────┘ │
        └───────────────────────────────┬───────────────────────────────┘
                                        │
                                        ▼
        ┌───────────────────────────────────────────────────────────────┐
        │              6. RESTITUTION & EXPORT MULTI-SUPPORTS           │
        │                                                               │
        │  ┌──────────────────────┐ ┌────────────────┐ ┌──────────────┐ │
        │  │    Application WPF   │ │  Rapport JSON  │ │ Compte-Rendu │ │
        │  │ • Vues 2D Tri-plans  │ │  Standardisé   │ │ PDF Médical  │ │
        │  │ • Rendu 3D           │ │  (Audit SaMD)  │ │ 4 Sections   │ │
        │  │ • Panneau Décisionnel│ │                │ │              │ │
        │  └──────────────────────┘ └────────────────┘ └──────────────┘ │
        └───────────────────────────────────────────────────────────────┘
```

---

## 🔄 Workflow Clinique & Étapes Détaillées du Pipeline

Le pipeline DeepBridge transforme l'examen radiologique brut en un rapport décisionnel complet selon les 6 étapes séquentielles suivantes :

---

### Étape 1 : Ingestion DICOM & Décompression CAB Haute Performance

L'application prend en charge les données radiologiques hospitalières brutes sous deux formes :
1. **Dossier de fichiers DICOM (`.dcm`) :** analyse récursive, exclusion des fichiers non-images (`SR`, `PR`, `KO`) et des coupes de repérage (*scouts/topogrammes*), puis sélection automatique de la série principale.
2. **Archives compressées Microsoft Cabinet (`.cab`) :** décompression en flux continu via `CabArchiveExtractor.cs` permettant de charger un examen complet de plus de 1500 coupes en **moins de 20 secondes** (gain x10 par rapport à la lecture de fichiers épars).

* **Tri spatial physique Z :** Pour garantir la cohérence anatomique, les coupes sont strictement ordonnées selon leur coordonnée physique réelle `ImagePositionPatient[2]`, éliminant les erreurs liées au tri alphabétique des noms de fichiers.
* **Étalonnage Hounsfield (HU) & Géométrie :** Conversion des pixels bruts en unités de densité Hounsfield et calcul du volume réel d'un voxel millimétrique à partir de `PixelSpacing` et `SliceThickness`.
* **Assurance Qualité Automatisée (QA) :** Le service `QAReportService.cs` vérifie immédiatement l'uniformité de l'espacement, détecte d'éventuelles coupes manquantes, et mesure le contraste artériel (`VascularContrastHU`) ainsi que le bruit de fond (`NoiseLevelSD`).

---

### Étape 2 : Prétraitement Volumétrique & Normalisation

Avant la segmentation, le volume 3D subit un conditionnement rigoureux pour maximiser la visibilité des vaisseaux :
* **Rehaussement adaptatif CLAHE 3D (`CLAHEProcessor.cs`) :** Égalisation locale d'histogramme pour rehausser le contraste des lumières artérielles peu injectées.
* **Réduction du bruit (`HUProcessor.cs`) :** Application de filtres 3D (médian et gaussien) pour atténuer le grain sans estomper les contours artériels.
* **Normalisation dynamique :** Recalibrage des densités dans l'intervalle $[0, 1]$ selon les bornes Hounsfield sélectionnées (`minHU` et `maxHU`), préparant le volume pour l'analyse géométrique.

---

### Étape 3 : Filtrage Vasculaire Frangi 3D (Détection Géométrique)

Le module de filtrage de Frangi 3D (`FrangiFilter.cs` et `VesselnessProcessor.cs`) constitue l'outil de référence pour isoler les artères carotides.

#### À quoi sert le filtre de Frangi ?
En scanner injecté, le produit de contraste iodé dans les artères ($150 - 450\text{ HU}$) présente des densités qui se chevauchent directement avec l'os cervical spongieux et cortical ($> 150\text{ HU}$). Un seuillage d'intensité simple est donc inefficace car il fusionne les artères avec les vertèbres et la mandibule.

Le filtre de Frangi résout ce problème par une **analyse de géométrie 3D locale** : plutôt que de regarder uniquement la brillance, il analyse la forme des structures :
* **Structures tubulaires / cylindriques (Artères)** : rehaussées avec un score maximal.
* **Structures planes (Surfaces osseuses, parois, fascias)** : éliminées et pénalisées.
* **Structures sphériques (Bruit, nodules, petites calcifications)** : rejetées.

#### Workflow des étapes du filtre de Frangi :

1. **Exploration multi-échelles ($\sigma = 1.0\text{ à }4.0\text{ mm}$) :**  
   L'arbre carotidien comporte des calibres variés (de la grosse carotide commune de 5 mm jusqu'aux zones de sténose serrée de moins de 1.5 mm). Le filtre explore plusieurs échelles de taille pour détecter chaque vaisseau à son diamètre optimal.
2. **Lissage gaussien 3D :**  
   Application d'un lissage 3D à chaque échelle pour éliminer le bruit à haute fréquence tout en respectant l'espacement millimétrique réel du scanner.
3. **Optimisation par saut de fond (*Fast-path Background Skipping*) :**  
   Pour chaque coupe axiale traitée en parallèle multi-cœurs, les voxels d'air et de fond hors-intérêt sont immédiatement ignorés sans calcul lourd, ce qui réduit le temps de calcul CPU de plus de 60% (~18 min $\to$ ~6 min).
4. **Analyse des courbures 3D (Matrice Hessienne & Cardano) :**  
   Calcul des variations spatiales de second ordre dans toutes les directions, puis décomposition spectrale analytique instantanée (méthode de Cardano) pour extraire les 3 courbures principales.
5. **Filtre de polarité (*Bright Vessels*) :**  
   Vérification stricte que la structure est plus claire que son voisinage immédiat (caractéristique du produit de contraste). Si ce n'est pas le cas, le score est mis à zéro.
6. **Calcul des indices de forme & Score de Vesselness :**  
   Évaluation des ratios géométriques (circularité transversale, étirement tubulaire, force du signal) pour attribuer à chaque voxel un score de probabilité vasculaire entre 0 et 1.
7. **Fusion multi-échelles (MIP) :**  
   Conservation du score maximal parmi toutes les échelles testées pour chaque voxel.
8. **Binarisation & Analyse de connexité 3D (BFS) :**  
   Seuillage de la carte de probabilité et parcours 3D en 26-connectivité pour isoler les deux principaux axes carotidiens (gauche et droit) et éliminer 100% des faux positifs résiduels.

---

### Étape 4 : Analyse Anatomique, Distinction ICA/ECA & Quantification NASCET

Une fois le masque vasculaire propre extrait :
* **Extraction des lignes centrales (*Centerlines 3D*) :** Suivi tridimensionnel du trajet des vaisseaux le long du cou.
* **Distinction anatomique Carotide Interne (ICA) vs Externe (ECA) :**  
  Classification automatique à la bifurcation :
  * **Carotide Interne (ICA)** : reconnue par son extension crânienne la plus haute vers la base du crâne et sa position anatomique plus postérieure.
  * **Carotide Externe (ECA)** : branches plus antérieures vers la face.
* **Quantification de Sténose NASCET :**  
  Mesure automatique du diamètre résiduel minimal ($D_{\min}$) au niveau du rétrécissement et du diamètre sain de référence ($D_{\text{ref}}$) :
  $$\text{Sténose NASCET (\%)} = \left(1 - \frac{D_{\min}}{D_{\text{ref}}}\right) \times 100$$
  Attribution du grade clinique international : *Normal (0%)*, *Léger (<50%)*, *Modéré (50-69%)*, *Sévère (70-99%)*, *Occlusion (100%)*.
* **Caractérisation Péri-vasculaire de la Plaque :**  
  Mesure des volumes de plaque en $\text{mm}^3$ dans la gaine artérielle (+2.5 mm autour de la lumière) avec exclusion de l'os, classés en 3 composantes :
  * **Plaque Lipidique / Molle** ($< 50\text{ HU}$) : plaque instable à risque de rupture.
  * **Plaque Fibreuse** ($50 - 130\text{ HU}$) : tissu fibreux intermédiaire.
  * **Plaque Calcifiée** ($> 130\text{ HU}$) : calcifications denses rigides.

---

### Étape 5 : Double Moteur d'Intelligence Artificielle (ONNX Runtime)

DeepBridge intègre deux modèles prédictifs haute performance exécutés nativement en C# (< 2 ms) :

1. **Aide Décisionnelle Thérapeutique (`clinical_predictor.onnx`) :**  
   Modèle multimodal entraîné sur 22 biomarqueurs cliniques et scanographiques (sténose NASCET, volumes de plaque, âge, comorbidités HTA/diabète/tabagisme, statut symptomatique). Il propose une orientation : **Chirurgie**, **Traitement Médical Optimal**, ou **Surveillance**.
2. **Prédicteur du Risque Chirurgical J30 (`surgical_risk_predictor.onnx`) :**  
   Modèle calibré sur la cohorte réelle hospitalière **BaseCarotide (658 patients réels)**. Il estime le **Taux de Succès sans Complication (%)**, le **Risque Global de Complication J30 (%)** décomposé en risque neurologique (AVC) et cardiaque (infarctus), et déclenche une alerte immédiate en cas de **Sur-risque opératoire** (ex : grand âge 88-91 ans).

---

### Étape 6 : Restitution Multi-Supports & Compte-Rendu Médical

* **Interface Interactive WPF :** Visualisation synchronisée axiale/sagittale/coronale, rendu volumique 3D, curseurs dynamiques et tableau de bord décisionnel.
* **Export JSON Standardisé (`ReportGenerator.cs`) :** Génération instantanée d'un rapport structuré complet pour l'audit et la traçabilité SaMD.
* **Compte-Rendu Médical PDF Hospitalier (`generate_clinical_pdf.py`) :** Génération automatisée via ReportLab d'un document imprimable en 4 sections avec tableaux récapitulatifs de la sténose bilatérale, de la composition de la plaque et de l'orientation thérapeutique.

---

---

## 🏷️ Carotid Labeler (Outil de Labellisation Web)

Outil de labellisation semi-automatique rapide pour les artères carotides cervicales et cérébrales sur angioscanner, produisant des masques NIfTI prêts pour nnU-Net.

* **Principe de croissance par graine 3D :** Un seul clic dans la lumière artérielle opacifiée propage le masque sur des centaines de coupes tout en s'arrêtant automatiquement aux contours osseux.
* **Gain de productivité :** Réduit le temps d'annotation d'une journée complète à moins de 15 minutes par patient.

| Valeur Label | Nom | Structure Anatomique |
|:---:|---|---|
| **1** | R-CCA | Carotide commune droite |
| **2** | L-CCA | Carotide commune gauche |
| **3** | R-ICA | Carotide interne droite |
| **4** | L-ICA | Carotide interne gauche |

---


## 🛠️ Tech Stack

| Écosystème C# / .NET 9.0 | Écosystème Python / IA |
|---|---|
| C# 13 / .NET 9.0, WPF (XAML) | Python 3.10+ / 3.11 / 3.12 |
| fo-dicom 5.1.3 / 5.2.3 | FastAPI & Uvicorn (Carotid Labeler) |
| SimpleITK (resampling & I/O) | ReportLab (Comptes-rendus PDF médicaux) |
| MathNet.Numerics 5.0 | scikit-learn & pandas |
| OpenCvSharp4 | Microsoft ONNX Runtime (`onnx`, `onnxruntime`, `skl2onnx`) |
| HelixToolkit (Rendu 3D Point Cloud & Mesh) | PyTorch & nnU-Net v2 |
| Microsoft.ML.OnnxRuntime 1.19 | nibabel, numpy, matplotlib, SHAP |
| MSTest / xUnit (57 tests unitaires réussis) | |

---

## 🚀 Guide d'Installation & Exécution (How to Run)

### Prérequis

- **.NET 9.0 SDK** (Windows 10/11 pour le client WPF)
- **Python 3.10+**
- Visual Studio 2022 ou Rider (avec charge de travail bureau .NET)

### 1. Lancer l'Application WPF

```bash
# Depuis la racine du projet
dotnet run --project DeepBridge/DeepBridge.csproj
```

Ou via le script PowerShell dédié :

```powershell
.\Run-DeepBridge.ps1
# Ou en ciblant directement un dossier DICOM :
.\Run-DeepBridge.ps1 -DicomFolder "C:\Data\Patient01\CTA_Neck"
```

### 2. Exécuter la Suite de Tests Unitaires (57 tests)

```bash
dotnet test DeepBridge.Tests/DeepBridge.Tests.csproj --verbosity normal
```

Ou via PowerShell :

```powershell
.\Run-Tests.ps1
```

### 3. Générer un Compte-Rendu PDF Médical Hospitalier

```bash
# Installer les dépendances Python
pip install -r requirements.txt

# Générer le PDF clinique à partir d'un rapport JSON produit
python scripts/generate_clinical_pdf.py data/reports/Report_<PatientID>_<Timestamp>.json
```

### 4. Lancer l'Outil Web Carotid Labeler

```bash
# Depuis la racine du projet
pip install -r requirements.txt
uvicorn app:app --reload --port 8000
```
Ouvrir [http://localhost:8000](http://localhost:8000) dans votre navigateur.

### 5. Entraîner et Mettre à Jour les Modèles IA

```bash
# Entraîner le modèle de risque chirurgical J30 sur BaseCarotide (658 patients)
python scripts/train_surgical_risk_model.py

# Entraîner le modèle décisionnel clinique multimodal
python scripts/train_model.py

# Valider l'intégrité du dataset nnU-Net
python scripts/validate_nnunet_dataset.py ./nnUNet_raw/Dataset001_Carotids
```

---

## 👥 Équipe & Rôles d'Ingénierie

> **Projet d'Innovation Master 2 MIAGE MBDS**

| Membre | Rôle & Responsabilités d'Ingénierie |
|---|---|
| **Jaafar Amadiaze** | Pipeline d'ingestion DICOM/CAB, traitement 3D, distinction ICA/ECA, modèles IA ONNX Risque chirurgical J30 , générateur PDF clinique|
| **Hiba Hmadad** | Traitement volumétrique, rééchantillonnage isotrope, PlaqueDetector, quantification NASCET , QA |
| **Salma Ighirouaiour** | Détection vasculaire, filtrage Frangi 3D, CalcificationDetector, labellisation NIfTI , Prédiction Clinique  |
| **Hiba El Bakkouri** | Validation clinique, Carotid Labeler, métriques AI vs Ground-Truth, tests unitaires et intégration |

> 📄 **Comptes-Rendus & Répartition des Tâches :**  
> Pour consulter le détail des contributions individuelles, les bilans de réalisations et les livrables d'évaluation, voir le dossier [`compte rendu/`](file:///c:/Users/dell/source/repos/DeepBridge_Project/compte%20rendu) :
> - 📊 [Répartition des Tâches (PDF)](file:///c:/Users/dell/source/repos/DeepBridge_Project/compte%20rendu/repartition_taches.pdf)
> - 📑 [Rapport de Projet DeepBridge (PDF)](file:///c:/Users/dell/source/repos/DeepBridge_Project/compte%20rendu/Rapport_Deep_Bridge.pdf)
> - 🖥️ [Support de Soutenance DeepBridge (PPTX)](file:///c:/Users/dell/source/repos/DeepBridge_Project/compte%20rendu/DeepBridge_Soutenance.pptx)



## 📋 Synthèse des Livrables Techniques

| Composant | Description Technique | Fichiers Clés |
| :--- | :--- | :--- |
| **Ingestion 3D et CAB** | Loader DICOM spatialisé par position Z, décompresseur d'archives CAB (< 20s) | `DeepBridge.Core/Services/DicomLoader.cs`, `DeepBridge.Core/Services/CabArchiveExtractor.cs` |
| **Filtrage 3D et Frangi** | Accélération Frangi multi-échelles, détection géométrique, saut de fond | `DeepBridge.Core/Vesselness/FrangiFilter.cs`, `DeepBridge.Processing/VesselnessProcessor.cs` |
| **Distinction ICA / ECA & Plaque** | Classification 3D bifurcation (ICA vs ECA), calcul péri-vasculaire strict, volumes mm³ | `DeepBridge.Processing/CenterlineExtractor.cs`, `DeepBridge.Processing/StenosisQuantifier.cs` |
| **Aide Décisionnelle Clinique IA (ONNX)** | Orientation thérapeutique (Chirurgie, Traitement Médical, Surveillance) via 22 biomarqueurs | `DeepBridge.AI/ClinicalPredictor.cs`, `models/clinical_predictor.onnx`, `scripts/train_model.py` |
| **Risque Chirurgical IA J30 (ONNX)** | Modèle calibré BaseCarotide (658 patients) : Succès sans complication, risque J30 & Sur-risque | `DeepBridge.AI/SurgicalRiskPredictor.cs`, `models/surgical_risk_predictor.onnx`, `scripts/train_surgical_risk_model.py` |
| **Générateur PDF Clinique 4 Sections** | Compte-rendu médical hospitalier avec quantification, plaque, double décision et risque J30 | `scripts/generate_clinical_pdf.py` |
| **Tests Unitaires (57 tests)** | Validation DICOM, bifurcation ICA/ECA, quantification NASCET, plaque, double IA et intégration | `DeepBridge.Tests/` |
