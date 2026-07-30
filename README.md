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
