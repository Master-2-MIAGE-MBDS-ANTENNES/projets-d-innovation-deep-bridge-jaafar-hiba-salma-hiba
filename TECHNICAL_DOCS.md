# DeepBridge AI — Documentation Technique Complète

> **Système d'Analyse 3D et d'Aide Décisionnelle pour les Sténoses Carotidiennes sur Angioscanner (CTA)**  
> **Master 2 MIAGE MBDS**

---

## 1. Vue d'Ensemble de l'Architecture

DeepBridge est une solution logicielle hybride C#/.NET 9 et Python conçue pour l'ingestion, le traitement tridimensionnel, la segmentation vasculaire, la quantification sténotique (critères NASCET) et l'aide décisionnelle thérapeutique et pronostique basée sur l'Intelligence Artificielle.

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
         │  • Isolation plaques denses │                 │   • Background Skipping     │
         └──────────────┬──────────────┘                 │   • ROI Cervicale           │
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

## 2. Ingestion DICOM, Décompression CAB et Étalonnage Physique

### 2.1 Ingestion CAB Haute Vitesse (`CabArchiveExtractor.cs`)
- Support natif des archives compressées Microsoft Cabinet (`.cab`) utilisées en milieu hospitalier.
- Décompression en flux continu d'examens complets (+1500 coupes) en **moins de 20 secondes**.

### 2.2 Tri Spatial et Reconstruction 3D (`DicomLoader.cs`)
- Tri physique strict selon le vecteur `ImagePositionPatient[2]` (axe anatomique Z).
- Détection et exclusion automatique des coupes de repérage (*Scouts / Topogrammes*) et des Structured Reports (`SR`, `PR`, `KO`).
- Assemblage du volume volumétrique tridimensionnel `float[Z, Y, X]`.

### 2.3 Étalonnage Hounsfield (HU) et Volume Voxel
- Conversion linéaire de densité radiologique :
  $$\text{HU} = \text{PixelValue} \times \text{RescaleSlope} + \text{RescaleIntercept}$$
- Calcul millimétrique du volume d'un voxel élémentaire :
  $$V_{\text{voxel}} = \text{SliceThickness} \times \text{PixelSpacing}_X \times \text{PixelSpacing}_Y \quad (\text{mm}^3)$$

### 2.4 Assurance Qualité (QA) Automatisée (`QAReportService.cs`)
- Vérification de l'intégrité de la série (continuité de l'espacement Z, détection des tranches manquantes).
- Mesure du contraste vasculaire moyen (`VascularContrastHU`) et du niveau de bruit de fond (`NoiseLevelSD`).

---

## 3. Filtrage Vasculaire et Segmentation 3D

### 3.1 Filtrage Frangi 3D Accéléré (`FrangiFilter.cs`)
- Analyse multi-échelles par matrice Hessienne 3D $H(x, y, z)$.
- **Optimisation Fast-path background skipping** : élimination immédiate des voxels hors-intérêt ($c \le 10^{-5}$) évitant la décomposition spectrale complète, réduisant le temps CPU de plus de 60%.
- Extraction de la composante tubulaire via les valeurs propres $|\lambda_1| \le |\lambda_2| \le |\lambda_3|$ :
  $$R_B = \frac{|\lambda_1|}{\sqrt{|\lambda_2 \lambda_3|}}, \quad R_A = \frac{|\lambda_2|}{|\lambda_3|}, \quad S = \sqrt{\lambda_1^2 + \lambda_2^2 + \lambda_3^2}$$
  $$V(\sigma) = \left(1 - \exp\left(-\frac{R_A^2}{2\alpha^2}\right)\right) \exp\left(-\frac{R_B^2}{2\beta^2}\right) \left(1 - \exp\left(-\frac{S^2}{2c^2}\right)\right)$$

### 3.2 Filtrage par Morphologie et Connexité 3D
- Algorithme de parcours BFS en 26-connectivité (`KeepLargestComponents`) pour éliminer les artefacts et ne préserver que l'arbre vasculaire carotidien bilatéral.

---

## 4. Distinction Anatomique ICA vs ECA et Quantification NASCET

### 4.1 Classification Anatomique à la Bifurcation (`CenterlineExtractor.cs`)
- Extraction de la ligne centrale 3D (*Centerline*) et suivi multi-branches à la bifurcation carotidienne.
- **Classification ICA vs ECA** :
  - **Carotide Interne (ICA)** : extension crânienne supérieure (Z maximal vers le canal carotidien pétreux) et position plus postérieure/dorsale.
  - **Carotide Externe (ECA)** : branches de vascularisation faciale plus antérieures/ventrales.

### 4.2 Formule NASCET & Classification Clinique (`StenosisQuantifier.cs`)
- Calcul rigoureux selon le standard international NASCET :
  $$\text{Sténose NASCET (\%)} = \left(1 - \frac{D_{\min}}{D_{\text{ref}}}\right) \times 100$$
  où $D_{\min}$ est le diamètre résiduel minimal au collet sténotique et $D_{\text{ref}}$ le diamètre de référence sain d'aval.
- Grades cliniques :
  - **Normal** : $0\%$
  - **Mild (Légère)** : $< 50\%$
  - **Moderate (Modérée)** : $50 - 69\%$
  - **Severe (Sévère)** : $70 - 99\%$
  - **Occlusion** : $100\%$

### 4.3 Caractérisation Tissulaire Péri-vasculaire de la Plaque
- Analyse restreinte à la couronne péri-vasculaire (+2,5 mm autour de la lumière) avec exclusion stricte de l'os cervical.
- Décomposition volumétrique en mm³ :
  - **Plaque Lipidique / Molle** ($< 50\text{ HU}$) : instable, vulnérable à la rupture.
  - **Plaque Fibreuse** ($50 - 130\text{ HU}$) : densité intermédiaire.
  - **Plaque Calcifiée** ($> 130\text{ HU}$) : calcifications denses et rigides.

---

## 5. Double Moteur d'Intelligence Artificielle (ONNX Runtime)

### 5.1 Aide Décisionnelle Thérapeutique (`clinical_predictor.onnx`)
- Modèle multimodal entraîné sur 22 biomarqueurs cliniques et scanographiques (NASCET, volumes de plaque, âge, comorbidités HTA/diabète/tabac, statut symptomatique).
- Orientation recommandée : **Chirurgie (Endartériectomie / Stenting)**, **Traitement Médical Optimal**, ou **Surveillance Échographique**.

### 5.2 Prédicteur du Risque Chirurgical J30 (`surgical_risk_predictor.onnx`)
- Entraîné sur la cohorte réelle hospitalière **BaseCarotide (658 patients)**.
- Modèle étalonné par `CalibratedClassifierCV` pour estimer :
  - **Taux de Succès sans Complication (%)**
  - **Risque Global de Complication J30 (%)**
  - Risques spécifiques : Neurologique (AVC/nerf) et Cardiaque (Infarctus/rythme).
  - Détection automatique du **Sur-risque opératoire** (ex : grand âge 88-91 ans).
- Inférence native C# en **moins de 2 ms** sans dépendance externe.

---

## 6. Formats de Restitution & Audits Médicaux

1. **Interface Graphique WPF** : Vues synchronisées axiale/sagittale/coronale, rendu 3D OpenTK/HelixToolkit, curseurs HU dynamiques et affichage des alertes de sur-risque.
2. **Rapport JSON SaMD (`ReportGenerator.cs`)** : Structure complète horodatée incluant métadonnées d'acquisition, mesures morphométriques, composition de la plaque, profil clinique, assurance qualité et disclaimer réglementaire.
3. **Compte-Rendu PDF Hospitalier (`generate_clinical_pdf.py`)** : Document médical standardisé en 4 sections avec tableaux de quantification artérielle et de densitométrie de plaque.

---

## 7. Suite de Tests et Validation

La suite automatisée comprend **57 tests unitaires** couvrant :
- Ingestion et validation DICOM (`DicomLoaderTests.cs`)
- Filtrage multi-échelles et Hessienne (`FrangiFilterTests.cs`)
- Égalisation de contraste CLAHE (`CLAHEProcessorTests.cs`)
- Détection de plaque et seuillage (`PlaqueDetectorTests.cs`)
- Quantification NASCET et distinction ICA/ECA (`StenosisQuantifierTests.cs`)
- Inférence ONNX décisionnelle et risque chirurgical (`ClinicalPredictorTests.cs`, `SurgicalRiskPredictorTests.cs`)
- Rendu volumique et intégration de pipeline (`VolumeRendererTests.cs`, `IntegrationTests.cs`)
