# DeepBridge

**DeepBridge** is an advanced C#/.NET 9 desktop application and AI-driven clinical decision support framework for the automated detection, 3D segmentation, and NASCET quantification of carotid artery stenosis from CT Angiography (CTA) DICOM scans.

The solution integrates multi-scale 3D Frangi vessel filtering, adaptive CLAHE contrast enhancement, 3D calcification/plaque detection, deep learning vessel segmentation (nnU-Net v2 via ONNX Runtime with automatic Frangi fallback), Dijkstra-based 3D centerline stenosis calculation, and a calibrated 22-feature XGBoost ML model to recommend evidence-based clinical pathways (*Surveillance*, *Medical Therapy*, or *Surgical Intervention*).

---

# 1. Project Overview

### Problem Addressed
Carotid artery stenosis is a primary cause of ischemic stroke. Accurately assessing luminal narrowing from CT Angiography requires precise 3D vessel isolation, distinction between calcified plaque and contrast-enhanced blood vessels, and standardized NASCET (North American Symptomatic Carotid Endarterectomy Trial) stenosis measurements. Manual slice-by-slice evaluation is time-consuming, operator-dependent, and prone to intra-observer variability.

### Key Functionalities
- **DICOM CT Volume Processing**: Automatic multi-slice series parsing, physics-based Z-spacing calculation, Hounsfield Unit (HU) rescaling, noise reduction (Median/Gaussian/Anisotropic Diffusion), and interactive 3D/2D rendering.
- **Hybrid Vessel Segmentation**: 
  - **AI Mode**: 3D nnU-Net v2 deep learning model (`deepbridge_carotids.onnx`) running via ONNX Runtime for multi-class carotid segment isolation.
  - **Classical Fallback**: Multi-scale 3D Frangi vesselness filter (Hessian matrix eigenvalue analysis) operating on 150–350 HU vascular windows when AI model is absent or fails.
- **Plaque & Calcification Detection**: 3D connected-component analysis and morphological closing in high HU ranges (130–800 HU / $\ge 400$ HU) to isolate calcified vessel walls.
- **NASCET Stenosis Quantification**: Centerline extraction and cross-sectional diameter measurement calculating luminal narrowing percentage:
  $$\text{Stenosis \%} = \left(1 - \frac{D_{\text{stenosis}}}{D_{\text{distal}}}\right) \times 100\%$$
- **Clinical Decision Predictor**: Calibrated 22-feature XGBoost/ONNX model trained on anatomical, plaque volume, and patient clinical risk factors to recommend clinical decision pathways with confidence scores and risk categorizations.
- **Quality Assurance & Clinical Reporting**: Automatic QA audits (`qa_report.json`, `global_status_report.csv`) and per-patient JSON clinical reports featuring mandatory medical disclaimers.

---

# 2. Architecture

DeepBridge follows a decoupled, multi-tiered architecture separating WPF interactive graphics, volume loading, vessel processing algorithms, ONNX AI inference, and Python ML model generation.

```
                  ┌─────────────────────────────────────────────────────────┐
                  │                    User / Radiologist                   │
                  └────────────────────────────┬────────────────────────────┘
                                               │
                                               ▼
┌─────────────────────────────────────────────────────────────────────────────────────────────┐
│ WPF Desktop Application (DeepBridge / .NET 9.0-windows)                                    │
│ ├── HelixToolkit 3D Point Cloud Viewport (Rescale/HU Thresholding)                           │
│ ├── 2D Multi-Planar Reconstruction (Axial, Sagittal, Coronal Slices)                         │
│ └── Interactive Controls, QA Status Logs & Clinical Report View                             │
└──────────────────────────────┬──────────────────────────────┬───────────────────────────────┘
                               │                              │
                               ▼                              ▼
┌─────────────────────────────────────────────┐  ┌───────────────────────────────────────────┐
│ DeepBridge.Core (.NET 9.0)                  │  │ DeepBridge.Processing (.NET 9.0)          │
│ ├── DicomLoader (fo-dicom DICOM parsing)    │  │ ├── VesselnessProcessor (3D Frangi)       │
│ ├── DicomVolume & ClinicalMetadata Models   │  │ ├── CLAHEProcessor (Slice Contrast)       │
│ ├── QAReportService (QA JSON/CSV Audits)    │  │ ├── PlaqueDetector (Calcification 3D)     │
│ ├── ReportGenerator (Patient JSON Reports)  │  │ ├── CenterlineExtractor (3D Skeleton)     │
│ └── VolumeRenderer (3D Point Cloud Gen)     │  │ └── StenosisQuantifier & NascentCalc      │
└──────────────────────────────┬──────────────┘  └────────────────────────────┬──────────────┘
                               │                                              │
                               └──────────────────────┬───────────────────────┘
                                                      │
                                                      ▼
┌─────────────────────────────────────────────────────────────────────────────────────────────┐
│ DeepBridge.AI (.NET 9.0)                                                                    │
│ ├── InferenceEngine.cs ──► Loads deepbridge_carotids.onnx (3D UNet Vessel Segmentation)      │
│ │                          └─► Graceful fallback to VesselnessProcessor (Frangi) if null    │
│ └── ClinicalPredictor.cs ─► Loads clinical_predictor.onnx & metadata.json                   │
│                            └─► 22-Feature Calibrated XGBoost Inference (Decision & Proba)   │
└─────────────────────────────────────────────────────────────────────────────────────────────┘
                                                      ▲
                                                      │ ONNX Artifacts
┌─────────────────────────────────────────────────────┴───────────────────────────────────────┐
│ Python AI / ML Pipeline (scripts/ & data/)                                                  │
│ ├── train_model.py ─────► 5-Fold Stratified CV, Isotonic Calibration, SHAP Diagnostics      │
│ ├── validate_model.py ──► Evaluates clinical_predictor.onnx on real patient reports         │
│ ├── export_onnx.py ─────► Exports trained PyTorch nnU-Net v2 checkpoints to ONNX            │
│ ├── validate_nnunet_dataset.py ─► Integrity checks for NIfTI segmentation datasets          │
│ └── validate_ai_vs_annotations.py ─► Computes Dice, Precision, Recall, & HD95 vs Ground Truth│
└─────────────────────────────────────────────────────────────────────────────────────────────┘
```

---

# 3. Technology Stack & Dependencies

### Desktop & C# Backend (.NET 9.0-windows)
- **Framework**: .NET 9.0 SDK (WPF Desktop Runtime)
- **DICOM Parsing**: `fo-dicom` (`FellowOakDicom` 5.1.3)
- **3D Visualization**: `HelixToolkit.Wpf`
- **ONNX Runtime**: `Microsoft.ML.OnnxRuntime` (1.19 / 1.20)
- **JSON Serialization**: `System.Text.Json` & `Newtonsoft.Json`
- **Test Framework**: `MSTest` (3.6.4), `Microsoft.NET.Test.Sdk`

### Python AI / ML Environment (Python 3.10+)
- **Core ML & Diagnostics**: `scikit-learn`, `xgboost`, `shap`, `matplotlib`, `pandas`, `numpy`, `scipy`
- **ONNX Export**: `skl2onnx`, `onnxmltools`, `onnx`, `onnxruntime`
- **3D Deep Learning Segmentation**: `torch`, `nnunetv2`, `nibabel`

---

# 4. Directory Structure

```
.
├── DeepBridge/                         # WPF Graphical User Interface
│   ├── MainWindow.xaml                 # Main layout: 3D Viewport, 2D Slices, Controls
│   ├── MainWindow.xaml.cs              # UI event handlers & pipeline execution logic
│   └── DeepBridge.csproj               # .NET 9.0-windows WPF project configuration
│
├── DeepBridge.Core/                    # Core Data Models & DICOM Services
│   ├── Models/                         # DicomVolume, ClinicalMetadata, ScanReports
│   ├── Services/                       # DicomLoader, HUProcessor, QAReportService, ReportGenerator
│   └── DeepBridge.Core.csproj          # .NET 9.0 class library
│
├── DeepBridge.Processing/              # Advanced Image Processing & NASCET Algorithms
│   ├── VesselnessProcessor.cs          # Multi-scale 3D Frangi filter (Hessian eigenvalues)
│   ├── CLAHEProcessor.cs               # Adaptive histogram equalization for 2D slices
│   ├── PlaqueDetector.cs               # 3D calcified plaque detection & morphology
│   ├── CenterlineExtractor.cs          # 3D centerline skeletonization
│   ├── NascentCalculator.cs            # NASCET stenosis percentage calculator
│   ├── StenosisQuantifier.cs           # Stenosis quantification & clinical grading
│   └── DeepBridge.Processing.csproj    # .NET 9.0 class library
│
├── DeepBridge.AI/                      # ONNX AI Engines
│   ├── InferenceEngine.cs              # 3D nnU-Net vessel segmentation engine with fallback
│   ├── ClinicalPredictor.cs            # Calibrated 22-feature XGBoost decision model
│   └── DeepBridge.AI.csproj            # .NET 9.0 class library
│
├── DeepBridge.Tests/                   # MSTest Unit & Integration Test Suite
│   ├── DicomLoaderTests.cs             # DICOM parsing & validation tests
│   ├── FrangiFilterTests.cs            # Multi-scale Frangi filter mathematical assertions
│   ├── CLAHEProcessorTests.cs          # CLAHE contrast adjustment tests
│   ├── PlaqueDetectorTests.cs          # Calcification detection tests
│   ├── StenosisQuantifierTests.cs      # Stenosis percentage & grading tests
│   ├── NascentCalculatorTests.cs       # NASCET geometric calculation tests
│   ├── InferenceEngineTests.cs         # AI vessel segmentation engine tests
│   ├── ClinicalPredictorTests.cs       # 8 comprehensive clinical model tests
│   ├── ReportGeneratorTests.cs         # JSON report generation & disclaimer tests
│   ├── IntegrationTests.cs             # Full synthetic volume end-to-end pipeline test
│   └── DeepBridge.Tests.csproj         # MSTest test runner project configuration
│
├── models/                             # Trained AI/ML Models & Diagnostic Artifacts
│   ├── clinical_predictor.onnx         # Exported ONNX clinical decision model
│   ├── clinical_predictor_metadata.json# Tensor names, features, thresholds & metadata
│   ├── confusion_matrix.png            # Test set evaluation confusion matrix
│   ├── feature_importance.png         # Bar plot of top feature importances
│   ├── shap_summary.png               # SHAP summary plot
│   └── shap_values.csv                # Mean absolute SHAP values per feature
│
├── data/                               # Clinical Datasets & Reports
│   ├── training_dataset.csv            # 22-feature training dataset (real + synthetic)
│   ├── clinical_decisions.csv          # Ground-truth decisions for validation
│   ├── reports/                        # Patient JSON reports for testing
│   └── validation_report.json          # Output report from model validation script
│
├── scripts/                            # Python Training, Export & Validation Utilities
│   ├── train_model.py                  # Trains, calibrates, & exports clinical decision model
│   ├── validate_model.py               # Runs ONNX validation on patient reports
│   ├── export_onnx.py                  # Exports PyTorch nnU-Net v2 checkpoints to ONNX
│   ├── validate_nnunet_dataset.py      # Checks integrity of NIfTI segmentation datasets
│   └── validate_ai_vs_annotations.py   # Validation dashboard (Dice, Precision, Recall, HD95)
│
├── DeepBridge_Project.slnx             # Visual Studio Solution File
├── Run-DeepBridge.ps1                  # PowerShell script to build & launch WPF app
└── Run-Tests.ps1                       # PowerShell script to build & run test suite
```

---

# 5. Core Pipeline & Features

### 1. DICOM Volume Loading & QA Auditing
- Scans target folders recursively, filtering out non-image files (SR, PR, KO) and localizer topograms.
- Groups slices by `SeriesInstanceUID` and sorts physically along the Z-axis using `ImagePositionPatient[2]`.
- Calculates physical slice thickness and converts raw pixel values to Hounsfield Units:
  $$\text{HU} = (\text{PixelValue} \times \text{RescaleSlope}) + \text{RescaleIntercept}$$
- Audits volume integrity for slice gaps and generates `qa_report.json` and updates `global_status_report.csv`.

### 2. Multi-Scale 3D Frangi Vessel Filtering
- Computes the 3D Hessian matrix for each voxel at multiple spatial scales ($\sigma \in [1.0, 3.0]\text{ mm}$).
- Extracts eigenvalues $|\lambda_1| \le |\lambda_2| \le |\lambda_3|$ to differentiate tubular vessel structures from bright blobs or planar structures:
  $$\mathcal{R}_A = \frac{|\lambda_2|}{|\lambda_3|}, \quad \mathcal{R}_B = \frac{|\lambda_1|}{\sqrt{|\lambda_2 \lambda_3|}}, \quad \mathcal{S} = \sqrt{\lambda_1^2 + \lambda_2^2 + \lambda_3^2}$$
  $$V_0(\sigma) = \left(1 - \exp\left(-\frac{\mathcal{R}_A^2}{2\alpha^2}\right)\right) \exp\left(-\frac{\mathcal{R}_B^2}{2\beta^2}\right) \left(1 - \exp\left(-\frac{\mathcal{S}^2}{2c^2}\right)\right)$$

### 3. 3D nnU-Net AI Segmentation & Hybrid Fallback
- `InferenceEngine.cs` feeds normalized HU volumes ($150–350\text{ HU}$) into `deepbridge_carotids.onnx`.
- If the model file is not present or an inference error occurs, the engine returns `null`, seamlessly triggering fallback to the classical 3D Frangi filter pipeline without interrupting clinical workflow.

### 4. NASCET Stenosis Quantification & Clinical Grading
- `CenterlineExtractor` skeletonizes the segmented vessel mask to construct a 3D vessel graph.
- Calculates cross-sectional vessel lumen diameter at the point of maximum constriction ($D_{\text{stenosis}}$) and at a healthy distal segment ($D_{\text{distal}}$).
- Maps stenosis percentage to standardized clinical grades:
  - **Normal**: $< 50\%$
  - **Mild**: $50\% - 69\%$
  - **Moderate**: $70\% - 79\%$
  - **Severe**: $80\% - 99\%$
  - **Occlusion**: $100\%$

### 5. Calibrated 22-Feature Clinical Decision Model
The `ClinicalPredictor.cs` model processes 22 clinical and anatomical features in canonical order:

| Index | Feature Name | Description |
|---|---|---|
| 0–3 | `nascet_left_common`, `nascet_right_common`, `nascet_left_internal`, `nascet_right_internal` | Stenosis % per carotid segment |
| 4–6 | `nascet_max`, `nascet_mean`, `nascet_asymmetry` | Aggregated NASCET metrics |
| 7–10 | `calc_vol_left_mm3`, `calc_vol_right_mm3`, `calc_vol_total_mm3`, `calc_vol_asymmetry` | Plaque calcification volumes ($\text{mm}^3$) |
| 11–12| `calc_density_mean_hu`, `calc_density_max_hu` | Plaque Hounsfield Unit density statistics |
| 13–15| `grade_max_encoded`, `bilateral_severe`, `symptomatic` | Clinical severity & symptom flags (TIA/Stroke) |
| 16–21| `age`, `sex_encoded`, `hypertension`, `diabetes`, `smoking`, `risk_score` | Patient demographics & cardiovascular risk score |

**Cardiovascular Risk Score Formula**:
$$\text{RiskScore} = (N_{\text{max}} \times 0.4) + (S_{\text{symptomatic}} \times 30) + (V_{\text{calc}} \times 0.01) + (\text{Age} \times 0.2) + (H_{\text{htn}} \times 5) + (D_{\text{diabetes}} \times 3) + (S_{\text{smoking}} \times 2)$$

**Clinical NASCET Recommendation Rules**:
- $\text{NASCET} \ge 70\% \text{ AND Symptomatic} = \text{true} \longrightarrow \mathbf{\text{Surgery}}$
- $\text{NASCET} \ge 70\% \text{ AND Symptomatic} = \text{false} \longrightarrow \mathbf{\text{Medical}}$
- $\text{NASCET } 50-69\% \text{ AND Symptomatic} = \text{true} \longrightarrow \mathbf{\text{Surgery}}$
- $\text{NASCET } 50-69\% \text{ AND Symptomatic} = \text{false} \longrightarrow \mathbf{\text{Medical}}$
- $\text{NASCET} < 50\% \longrightarrow \mathbf{\text{Surveillance}}$

---

# 6. Setup & Installation

### System Prerequisites
- **Operating System**: Windows 10 / Windows 11 (required for WPF Desktop application)
- **Software Development Kit**: **.NET 9.0 SDK** ([Download .NET 9.0](https://dotnet.microsoft.com/download/dotnet/9.0))
- **Python Environment**: Python 3.10+ (for ML model training and validation scripts)

### Installation Steps

1. **Clone the Repository**:
   ```bash
   git clone https://github.com/Master-2-MIAGE-MBDS-ANTENNES/projets-d-innovation-deep-bridge-jaafar-hiba-salma-hiba.git
   cd projets-d-innovation-deep-bridge-jaafar-hiba-salma-hiba
   ```

2. **Restore .NET Dependencies**:
   ```bash
   dotnet restore DeepBridge_Project.slnx
   ```

3. **Install Python Environment**:
   ```bash
   python -m venv venv
   .\venv\Scripts\activate
   pip install torch onnx onnxruntime nnunetv2 nibabel numpy pandas scikit-learn xgboost shap matplotlib skl2onnx onnxmltools scipy
   ```

---

# 7. Running the Application

### Option A: Launching via PowerShell Script (Recommended)
```powershell
# Open PowerShell in repo root and run:
.\Run-DeepBridge.ps1

# Or open directly with a target DICOM series folder:
.\Run-DeepBridge.ps1 -DicomFolder "C:\Data\Patients\Patient01\CTA_Carotid"
```

### Option B: Launching via .NET CLI
```bash
# Build and run the WPF desktop application
dotnet run --project DeepBridge/DeepBridge.csproj --configuration Release
```

---

# 8. Test Suite Execution

The repository features a full suite of **41 MSTest unit and integration tests** covering image processing, AI engines, DICOM loaders, and NASCET metrics.

### Running All Tests via PowerShell Script
```powershell
.\Run-Tests.ps1
```

### Running Tests via .NET CLI

- **Run Only Clinical Predictor Tests**:
  ```bash
  dotnet test --filter "FullyQualifiedName~ClinicalPredictorTests"
  ```

- **Run Entire Test Suite**:
  ```bash
  dotnet test DeepBridge.Tests/DeepBridge.Tests.csproj --logger "console;verbosity=normal"
  ```

---

# 9. AI / ML Training & Validation Pipelines

### 1. Training the Clinical Decision Model
To retrain the calibrated XGBoost model on `data/training_dataset.csv`:
```bash
python scripts/train_model.py
```
*Outputs generated in `models/`*:
- `clinical_predictor.onnx`
- `clinical_predictor_metadata.json`
- `confusion_matrix.png`, `feature_importance.png`, `shap_summary.png`, `shap_values.csv`

### 2. Validating the ONNX Model on Real Patient Reports
To evaluate model performance on real patient JSON reports (`data/reports/`) paired with ground-truth decisions (`data/clinical_decisions.csv`):
```bash
python scripts/validate_model.py
```
*Output generated*: `data/validation_report.json`

### 3. nnU-Net Segmentation Dataset Validation & ONNX Export
- **Validate NIfTI Segmentation Dataset**:
  ```bash
  python scripts/validate_nnunet_dataset.py ./nnUNet_raw/Dataset001_Carotids
  ```
- **Export Trained PyTorch Checkpoint to ONNX**:
  ```bash
  python scripts/export_onnx.py ./nnUNet_results/Dataset001_Carotids/fold_0 ./models/deepbridge_carotids.onnx
  ```

### 4. Validation Dashboard (AI vs. Ground-Truth Annotations)
To compute Dice, Precision, Recall, and Hausdorff95 distance metrics:
```bash
python scripts/validate_ai_vs_annotations.py
```

---

# 10. Data Formats & Generated Reports

### 1. Per-Patient JSON Clinical Report (`Report_*.json`)
Generated by `ReportGenerator.cs`, combining patient findings, quality metrics, and clinical decision output:
```json
{
  "PatientID": "PATIENT_001",
  "source_study_name": "CTA_Carotid_Neck",
  "generated_report_file": "Report_PATIENT_001_20260823_193000.json",
  "GeneratedAt": "2026-08-23T19:30:00Z",
  "UsedAIPipeline": true,
  "SliceThicknessMm": 1.0,
  "PixelSpacingMm": 0.488,
  "ClinicalProfile": {
    "Age": 65,
    "Sex": "M",
    "IsSymptomatic": true,
    "Hypertension": true,
    "Diabetes": false,
    "Smoking": true,
    "CalculatedRiskScore": "High"
  },
  "ImageQuality": {
    "VascularContrastHU": 340.5,
    "ContrastQuality": "Optimal",
    "NoiseLevelSD": 14.2,
    "SliceThicknessMm": 1.0,
    "SpacingConsistent": true,
    "IsComplete": true
  },
  "StenosisFindings": [
    {
      "Side": "Left",
      "StenosisPercent": 78.0,
      "Grade": "Severe"
    }
  ],
  "derived_decision": "surgery",
  "clinical_prediction": {
    "recommendation": "Surgery",
    "confidence": 0.885,
    "probability_surveillance": 0.021,
    "probability_medical": 0.094,
    "probability_surgery": 0.885,
    "is_high_risk": true,
    "requires_urgent_review": true,
    "top_influencing_factors": [
      "Severe stenosis (78%)",
      "Symptomatic patient"
    ],
    "clinical_justification": "Surgical intervention recommended due to severe stenosis or high symptom burden.",
    "model_type": "XGBClassifier",
    "prediction_date": "2026-08-23T19:30:00Z"
  },
  "disclaimer": "This prediction is a decision support tool only. Clinical judgment of a qualified physician is required before any treatment decision."
}
```

### 2. Quality Assurance Audit Reports
- **Individual Scan Report**: `qa_report.json` saved in the patient directory.
- **Global Batch Audit**: `global_status_report.csv` aggregating slice counts, spacing warnings, and QA status (`OK` or `Problème`).

---

*DeepBridge AI — Master 2 MIAGE MBDS Innovation Project*
