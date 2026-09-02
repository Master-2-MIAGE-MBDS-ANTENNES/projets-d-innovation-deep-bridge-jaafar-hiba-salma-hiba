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

DeepBridge intègre une architecture décisionnelle et pronostique à **double modèle d'Intelligence Artificielle**, exécutée nativement en C# (< 2 ms) via `Microsoft.ML.OnnxRuntime` sans dépendance Python :

```
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │                       DOUBLE MOTEUR D'INTELLIGENCE ARTIFICIELLE                           │
 ├───────────────────────────────────────────────────────────┬───────────────────────────────┤
 │  MODÈLE 1 : AIDE DÉCISIONNELLE CLINIQUE                   │ MODÈLE 2 : RISQUE CHIRURGICAL │
 │  (clinical_predictor.onnx)                                │ (surgical_risk_predictor.onnx)│
 ├───────────────────────────────────────────────────────────┼───────────────────────────────┤
 │ • 22 Biomarqueurs scanographiques et cliniques            │ • Entraîné sur BaseCarotide   │
 │ • Orientation : Chirurgie / Médical / Surveillance        │   (658 patients réels)        │
 │ • Probabilités de classe étalonnées & Indice de confiance │ • Taux de succès à J30 (%)    │
 │ • Explicabilité SHAP & Feature Importance                 │ • Risque Neuro & Cardiaque    │
 │                                                           │ • Détection de Sur-risque     │
 └───────────────────────────────────────────────────────────┴───────────────────────────────┘
```

#### 1. Modèle 1 — Aide Décisionnelle Thérapeutique (`clinical_predictor.onnx` & `ClinicalPredictor.cs`)

* **Objectif Médical :**  
  Aider le praticien et le collège médical à déterminer la meilleure prise en charge thérapeutique personnalisée (**Chirurgie / Endartériectomie**, **Traitement Médical Optimal**, ou **Surveillance Échographique**) conformément aux recommandations internationales (NASCET / ESVS).

* **Vecteur d'Entrée Standardisé à 22 Biomarqueurs :**  
  Le modèle analyse un vecteur d'entrée strict combinant les données scanographiques 3D et le profil clinique :
  1. `nascet_left_common` / `nascet_right_common` : Sténose des carotides communes (% NASCET).
  2. `nascet_left_internal` / `nascet_right_internal` : Sténose des carotides internes (% NASCET).
  3. `nascet_max` / `nascet_mean` / `nascet_asymmetry` : Synthèse sténotique et asymétrie gauche/droite.
  4. `calc_vol_left_mm3` / `calc_vol_right_mm3` / `calc_vol_total_mm3` / `calc_vol_asymmetry` : Volumes de plaque calcifiée en $\text{mm}^3$.
  5. `calc_density_mean_hu` / `calc_density_max_hu` : Densitométrie Hounsfield moyenne et maximale.
  6. `grade_max_encoded` : Grade clinique maximal (0=Normal, 1=Léger, 2=Modéré, 3=Sévère, 4=Occlusion).
  7. `bilateral_severe` : Présence d'une sténose bilatérale sévère ($\ge 70\%$).
  8. `symptomatic` : Statut neurologique (1 = AIT/AVC récent, 0 = Asymptomatique).
  9. `age`, `sex_encoded` (0=F, 1=M).
  10. `hypertension`, `diabetes`, `smoking` : Comorbidités cardiovasculaires majeures.
  11. `risk_score` : Score composite intégrant sténose, symptômes, âge, volume de plaque et facteurs de risque :
      $$\text{RiskScore} = 0.4 \cdot \text{NASCET}_{\max} + 30 \cdot \text{Symptomatique} + 0.01 \cdot V_{\text{plaque}} + 0.2 \cdot \text{Âge} + 5 \cdot \text{HTA} + 3 \cdot \text{Diabète} + 2 \cdot \text{Tabagisme}$$

* **Entraînement, Modélisation & Explicabilité :**  
  * Entraîné sur un jeu de données de 236 patients combinant examens réels synchronisés (`data/clinical_decisions.csv`) et augmentation supervisée.
  * Validation croisée stratifiée 5-folds (`StratifiedKFold`) évaluant Random Forest, Gradient Boosting et XGBoost.
  * **Interprétabilité clinique :** Analyse des valeurs de **SHAP** (`models/shap_summary.png`, `models/shap_values.csv`) et calcul de l'importance des variables (`models/feature_importance.png`) pour justifier chaque recommandation.

* **Sorties Produites en C# :**  
  * Décision recommandée (`RecommendedDecision` : *Surgery*, *Medical*, *Surveillance*).
  * Indice de confiance global (`Confidence` $\in [0, 1]$).
  * Distribution complète des probabilités étalonnées (`ProbabilitySurgery`, `ProbabilityMedical`, `ProbabilitySurveillance`).

---

#### 2. Modèle 2 — Prédicteur Pronostique du Risque Chirurgical J30 (`surgical_risk_predictor.onnx` & `SurgicalRiskPredictor.cs`)

* **Rôle Médical Fondamental & Évaluation de la Balance Bénéfice/Risque :**  
  * Une sténose sévère ($> 70\%$) ne justifie pas systématiquement une chirurgie si le danger de l'intervention dépasse le bénéfice escompté.
  * Ce modèle résout le problème critique des **fausses indications opératoires** : il identifie les patients à haut risque (ex : patient âgé de 88-91 ans avec 89% de sténose chez qui le risque d'AVC per-opératoire ou de décès à 30 jours est prohibitif) pour éviter un geste invasif délétère.

* **Cohorte Réelle Hospitalière d'Entraînement (BaseCarotide) :**  
  * Entraîné sur les **658 patients réels** de la cohorte chirurgicale hospitalière *BaseCarotide* (`BaseCarotideAnonymisee.xlsx`).
  * Variable cible supervisée réelle : `Compliq_30j` (survenue d'un AVC per/post-opératoire, AIT, infarctus du myocarde, lésion d'un nerf crânien ou décès dans les 30 jours suivant l'intervention).

* **Calibration Probabiliste Rigoureuse :**  
  * Utilisation d'un classifieur étalonné par validation croisée (`CalibratedClassifierCV(method='sigmoid', cv=3)`) afin de convertir les scores bruts en probabilités statistiques fiables et directement interprétables par les chirurgiens vasculaires.

* **Ce que le Modèle Fournit au Praticien :**  
  * **Taux de Succès sans Complication (%)** : Probabilité que le patient sorte de l'intervention sans aucune séquelle post-opératoire à 30 jours (ex : $83.9\%$ ou $88.0\%$).
  * **Risque Global de Complication J30 (%)** : Risque cumulé d'événement indésirable majeur à 30 jours (ex : $16.1\%$ ou $12.0\%$).
  * **Décomposition Pronostique Fine :**  
    - *Risque Neurologique* (AVC per-opératoire, accident ischémique, paralysie de nerf crânien).  
    - *Risque Cardiaque* (Infarctus aigu du myocarde, décompensation, trouble du rythme).
  * **Détection Automatique du Sur-risque (`IsHighRisk`) :**  
    Alerte immédiate affichée dans l'interface si le risque dépasse les seuils limites internationaux ESVS (**$> 6\%$** pour les patients symptomatiques, **$> 3\%$** pour les asymptomatiques).
  * **Orientation Collégiale en RCP :** En cas de sur-risque détecté, le système formule une synthèse décisionnelle explicite recommandant un *« Traitement Médical Optimal et concertation collégiale en Réunion de Concertation Pluridisciplinaire (RCP) »*.

---

### Étape 6 : Restitution Multi-Supports & Compte-Rendu Médical

* **Interface Interactive WPF :** Visualisation synchronisée axiale/sagittale/coronale, rendu volumique 3D, curseurs dynamiques et tableau de bord décisionnel.
* **Export JSON Standardisé (`ReportGenerator.cs`) :** Génération instantanée d'un rapport structuré complet pour l'audit et la traçabilité SaMD.
* **Compte-Rendu Médical PDF Hospitalier (`generate_clinical_pdf.py`) :** Génération automatisée via ReportLab d'un document imprimable en 4 sections avec tableaux récapitulatifs de la sténose bilatérale, de la composition de la plaque et de l'orientation thérapeutique.

---

## 🏷️ Carotid Labeler — Outil de Labellisation Web Haute Performance

Le **Carotid Labeler** est une application web intégrée (`app.py`, `engine.py`, `db.py`, `index.html`) développée pour accélérer massivement la constitution du jeu de données d'apprentissage pour nnU-Net à partir d'angioscanners (CTA).

```
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │                       ARCHITECTURE DU CAROTID LABELER                                     │
 ├───────────────────────────────────────────────────────────────────────────────────────────┤
 │  [ Frontend HTML5 / Canvas 2D ] ◄── REST API (JSON / PNG) ──► [ Backend FastAPI (app.py) ]│
 │  • Navigation axiale fluide (molette)                          • Moteur SimpleITK         │
 │  • Superposition multi-labels 1 à 4                            • SQLite DB (db.py)        │
 │  • Outils Graine 3D / Pinceau / Gomme                          • Auto-save .npz           │
 │  • Fenêtrage HU dynamique (Center/Width)                       • Exporteur NIfTI .nii.gz  │
 └───────────────────────────────────────────────────────────────────────────────────────────┘
```

### 1. Pourquoi cette approche ? (Gain x30 de productivité)
* **La contrainte clinique :** Un examen CTA cervical compte généralement entre 500 et 1200 coupes axiales. Peindre manuellement les artères carotides tranche par tranche prend entre **6 et 8 heures par patient**.
* **Le principe de Croissance par Graine 3D (*3D Region Growing*) :**  
  Le produit de contraste iodé rehausse intensément la lumière artérielle (bande de densité $150\text{ à }450\text{ HU}$). Un **seul clic de l'annotateur** à l'intérieur de la carotide déclenche une propagation volumétrique 3D instantanée le long du vaisseau sur des centaines de coupes.
* **Barrière osseuse naturelle :** L'algorithme exclut automatiquement les voxels d'os cortical ($> 400\text{ HU}$), ce qui empêche toute fuite dans les structures vertébrales ou mandibulaires.
* **Résultat :** Le temps d'annotation complet par patient passe de 8 heures à **moins de 15 minutes** (validé sur une série réelle de 1059 coupes où un seul clic a segmenté 240 coupes propres).

### 2. Nomenclature des Labels & Inversion Latérale Médicale
L'outil applique la convention d'annotation standardisée en 4 classes multi-labels :

| Valeur Label | Code | Structure Anatomique | Couleur Interface |
|:---:|:---:|---|:---:|
| **1** | **CCG** | Carotide Commune Gauche (*L-CCA*) | 🔵 Bleu cyan |
| **2** | **CCD** | Carotide Commune Droite (*R-CCA*) | 🔴 Rouge |
| **3** | **CIG** | Carotide Interne Gauche (*L-ICA*) | 🟢 Vert |
| **4** | **CID** | Carotide Interne Droite (*R-ICA*) | 🟡 Jaune |
| **0** | **BG** | Fond / Tissus mous (*Background*) | Transparent |

> ⚠️ **Règle d'inversion latérale radiologique :**  
> Conformément aux standards de visualisation médicale, la **DROITE du patient apparaît à GAUCHE de l'écran**. L'interface affiche un rappel visuel permanent sur chaque coupe pour garantir l'exactitude des côtés anatomiques.

### 3. Fonctionnalités & Boîte à Outils Complète
* **Mode Graine 3D (Seed Growth) :** Détection de composantes connexes 3D bornées en HU pour faire croître un vaisseau en un clic.
* **Mode Pinceau (Brush) & Gomme (Eraser) :** Outils de retouche manuelle avec rayon ajustable pour peaufiner les zones délicates (notamment le siphon carotidien à la base du crâne).
* **Fenêtrage HU dynamique :** Curseurs interactifs *Window Center* et *Window Width* pour adapter le contraste à la qualité d'injection du scanner.
* **Historique & Annulation :** Pile *Undo/Redo* complète jusqu'à 20 niveaux (`STATE["undo_stack"]`).
* **Persistance SQLite & Auto-sauvegarde :** Chaque modification est automatiquement synchronisée dans `.carotid_labels.npz` et enregistrée dans la base SQLite locale (`db.py`).
* **Export NIfTI certifié :** Génération de masques `.nii.gz` alignés au voxel près avec la série CT originale (mêmes origine, spacing et matrice d'orientation).

---

## 🧠 Pipeline Deep Learning 3D (nnU-Net v2 & Inférence ONNX C#)

Pour automatiser la segmentation complète des carotides sans intervention humaine, DeepBridge intègre la chaîne d'entraînement et de déploiement basée sur **nnU-Net v2** (le standard d'excellence biomédicale).

```
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │                          CHAÎNE DE TRAITEMENT nnU-Net v2 3D                               │
 └───────────────────────────────────────────────────────────────────────────────────────────┘
                                               │
                                               ▼
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │ 1. CONVERSION DICOM/NPZ ➔ nnU-Net RAW (convert_nnunet.py)                                 │
 │ • imagesTr/case_XXXX_0000.nii.gz (Volumes CT)                                             │
 │ • labelsTr/case_XXXX.nii.gz (Masques multi-labels 0 à 4)                                  │
 │ • dataset.json (Métadonnées, 5 classes, modalité CT)                                      │
 └─────────────────────────────────────────────┬─────────────────────────────────────────────┘
                                               │
                                               ▼
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │ 2. CONTRÔLE D'INTÉGRITÉ & VALIDATION (scripts/validate_nnunet_dataset.py)                 │
 │ • Validation de l'alignement géométrique (Matrices affines, spacing, dimensions Z,Y,X)    │
 │ • Vérification des valeurs entières de labels (0-4) et détection des cas corrompus        │
 └─────────────────────────────────────────────┬─────────────────────────────────────────────┘
                                               │
                                               ▼
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │ 3. PRÉTRAITEMENT & ENTRAÎNEMENT 3D FULLRES (GPU Cloud A100 / Colab Pro+)                  │
 │ • Fingerprinting du dataset : nnUNetv2_plan_and_preprocess -d 001                         │
 │ • Entraînement 3D U-Net Full Resolution : nnUNetv2_train 001 3d_fullres 0 --npz           │
 │ • Optimisation combinée de la fonction de perte Dice + Cross-Entropy                      │
 └─────────────────────────────────────────────┬─────────────────────────────────────────────┘
                                               │
                                               ▼
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │ 4. EXPORTATION DU MODÈLE VERS ONNX (scripts/export_onnx.py)                               │
 │ • Conversion PyTorch (.pth) ➔ ONNX avec dimensions spatiales dynamiques [1, 1, Z, Y, X]  │
 │ • Validation ONNX Runtime et vérification des tenseurs d'entrée/sortie                    │
 └─────────────────────────────────────────────┬─────────────────────────────────────────────┘
                                               │
                                               ▼
 ┌───────────────────────────────────────────────────────────────────────────────────────────┐
 │ 5. MOTEUR D'INFÉRENCE C# & PIPELINE HYBRIDE (DeepBridge.AI/InferenceEngine.cs)            │
 │ • Inférence C# native haute vitesse via Microsoft.ML.OnnxRuntime                          │
 │ • Pipeline Hybride Résilient : Inférence IA prioritaire ➔ Fallback automatique Frangi 3D  │
 └───────────────────────────────────────────────────────────────────────────────────────────┘
```

### 1. Conversion Automatisée (`convert_nnunet.py`)
Ce script analyse l'ensemble des dossiers de patients labellisés et construit la structure de dataset normalisée requise par nnU-Net v2 :
* `imagesTr/case_0000_0000.nii.gz` : examens tomodensitométriques complets.
* `labelsTr/case_0000.nii.gz` : masques de vérité terrain annotés (valeurs 0 à 4).
* `dataset.json` : dictionnaire de métadonnées décrivant le nom du jeu de données, les modalités d'acquisition, les noms de classes et le nombre de cas d'entraînement.

### 2. Validation de l'Intégrité du Dataset (`scripts/validate_nnunet_dataset.py`)
Avant de lancer un entraînement GPU coûteux, ce script vérifie 100% du jeu de données :
* **Tolérance géométrique stricte ($< 0.01\text{ mm}$) :** Vérifie que chaque image et son masque partagent exactement la même matrice d'orientation, la même origine spatiale et le même espacement voxel millimétrique.
* **Vérification des labels :** S'assure de l'absence de valeurs hors de l'ensemble $\{0, 1, 2, 3, 4\}$ et signale d'éventuels masques vides.
* **Contrôle de conformité `dataset.json` :** Vérifie la présence des champs obligatoires (`numTraining`, `channel_names`, `labels`, `file_ending`).

### 3. Entraînement 3D Full-Resolution
* **Empreinte automatique du dataset (*Fingerprint*) :** Analyse automatique des percentiles HU, de la distribution des tailles de vaisseaux et du spacing médian pour générer les plans d'entraînement optimaux (`nnUNetv2_plan_and_preprocess -d 001`).
* **Architecture 3D U-Net :** Entraînement en résolution 3D native (`3d_fullres`) avec convolutions 3D résiduelles, normalisation par instance et fonction de perte hybride *Dice + Cross-Entropy*.

### 4. Exportation ONNX (`scripts/export_onnx.py`)
* Extrait les poids optimaux du checkpoint (`checkpoint_best.pth` ou `checkpoint_final.pth`).
* Exporte le réseau au format universel **ONNX** avec des dimensions spatiales dynamiques `[1, 1, Z, Y, X]`, permettant au modèle de traiter des volumes tomodensitométriques de n'importe quelle taille sans ré-échantillonnage arbitraire.
* Affiche les noms exacts des tenseurs d'entrée (`INPUT_TENSOR_NAME`) et de sortie (`OUTPUT_TENSOR_NAME`) nécessaires pour la configuration C#.

### 5. Inférence C# & Pipeline Hybride Résilient (`InferenceEngine.cs`)
* **Exécution C# native :** Inférence directe dans la solution .NET 9 via `Microsoft.ML.OnnxRuntime`, sans nécessiter d'interpréteur Python lors du déploiement chez l'utilisateur final.
* **Architecture Hybride de Tolérance aux Pannes :**
  $$\text{Pipeline} = \begin{cases} \text{Segmentation nnU-Net ONNX} & \text{si modèle présent et valide} \\ \text{Filtrage géométrique Frangi 3D} & \text{en cas de fallback / absence du modèle} \end{cases}$$
  Cette conception garantit qu'un rapport clinique peut être produit sans interruption quel que soit l'environnement matériel.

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
| **Segmentation Vasculaire 3D nnU-Net** | Outil de labellisation, convertisseur de dataset, validation d'intégrité, export ONNX | `app.py`, `engine.py`, `convert_nnunet.py`, `scripts/validate_nnunet_dataset.py`, `scripts/export_onnx.py`, `DeepBridge.AI/InferenceEngine.cs` |
| **Générateur PDF Clinique 4 Sections** | Compte-rendu médical hospitalier avec quantification, plaque, double décision et risque J30 | `scripts/generate_clinical_pdf.py` |
| **Tests Unitaires (57 tests)** | Validation DICOM, bifurcation ICA/ECA, quantification NASCET, plaque, double IA et intégration | `DeepBridge.Tests/` |
