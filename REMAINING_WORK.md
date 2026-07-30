# What Still Needs To Be Done — DeepBridge AI

This document tracks every remaining task before the project can be considered
complete. Items are listed in execution order — each task lists what blocks it,
so the team always knows what to work on next.

---

## 1. Finish Patient Annotations

| | |
|---|---|
| **Task** | Complete manual carotid segmentation for patients 51 → 75 |
| **Owner** | Person D |
| **Blocked by** | Nothing — can start immediately |
| **Estimated effort** | ~10 days (30 min per patient × 25 patients) |
| **Entry point / command** | Open ITK-SNAP or 3D Slicer, load each DICOM, paint labels 1-4 on carotid segments, export to NIfTI |
| **Acceptance criterion** | `python scripts/validate_nnunet_dataset.py ./nnUNet_raw/Dataset001_Carotids` exits with code 0 on all 75 patients |

---

## 2. Run nnU-Net Dataset Fingerprint + Preprocessing

| | |
|---|---|
| **Task** | Run nnU-Net preprocessing on the full annotated dataset |
| **Owner** | Person C |
| **Blocked by** | Task 1 — annotations must be complete and validated |
| **Estimated effort** | 2–4 hours (automated, runs on CPU) |
| **Entry point / command** | On the cloud GPU machine after setting env vars: |

```bash
# Set environment variables
export nnUNet_raw="./nnUNet_raw"
export nnUNet_preprocessed="./nnUNet_preprocessed"
export nnUNet_results="./nnUNet_results"

# Run experiment planning (fingerprint the dataset)
nnUNetv2_plan_and_preprocess -d 001 --verify_dataset_integrity

# Validate preprocessing output
python scripts/validate_nnunet_dataset.py ./nnUNet_raw/Dataset001_Carotids
```

---

## 3. nnU-Net Training on Cloud GPU

| | |
|---|---|
| **Task** | Train the 3-D nnU-Net segmentation model on the carotid dataset |
| **Owner** | Person C |
| **Blocked by** | Task 2 — preprocessing must be complete |
| **Estimated effort** | 12–24 hours of GPU compute (Colab Pro+ / RunPod A100) |
| **Entry point / command** | |

```bash
# Train fold 0 (add -f 1 2 3 4 for full 5-fold cross-validation)
nnUNetv2_train 001 3d_fullres 0 --npz

# Monitor training (check loss curves):
#   nnUNet_results/Dataset001_Carotids/nnUNetTrainer__nnUNetPlans__3d_fullres/fold_0/progress.png
```

| Platform | Estimated cost |
|---|---|
| Google Colab Pro+ (A100 40 GB) | ~$10–15 for a full run |
| RunPod (A100 80 GB) | ~$1.50/hr × 15 hr ≈ $22 |

---

## 4. ONNX Export

| | |
|---|---|
| **Task** | Convert the trained PyTorch checkpoint to a `.onnx` file |
| **Owner** | Person C |
| **Blocked by** | Task 3 — training must be complete |
| **Estimated effort** | 30 minutes |
| **Entry point / command** | |

```bash
python scripts/export_onnx.py \
    ./nnUNet_results/Dataset001_Carotids/nnUNetTrainer__nnUNetPlans__3d_fullres/fold_0 \
    ./models/deepbridge_carotids.onnx
```

After running:
1. Copy the printed `INPUT_TENSOR_NAME` and `OUTPUT_TENSOR_NAME` values
2. Update those constants in `DeepBridge.AI/InferenceEngine.cs`

---

## 5. Wire InferenceEngine.cs into the C# Pipeline (Hybrid Mode)

| | |
|---|---|
| **Task** | Replace the placeholder skeleton with a working call in the main pipeline, with Frangi fallback |
| **Owner** | Person A |
| **Blocked by** | Task 4 — `.onnx` file must exist and tensor names must be confirmed |
| **Estimated effort** | 3–4 hours |
| **Entry point / command** | Edit `MainWindow.xaml.cs`, `OnShowVesselMaskClick()` method |

Hybrid logic to implement:

```csharp
// In OnShowVesselMaskClick (or a new OnRunAIPipelineClick handler):
using var engine = new DeepBridge.AI.InferenceEngine("./models/deepbridge_carotids.onnx");

bool[,,]? aiMask = null;
if (engine.IsModelLoaded())
{
    aiMask = engine.Predict(_currentVolume.VoxelData); // raw HU
}

// Hybrid: use AI result if available, otherwise fall back to Frangi
if (aiMask != null)
{
    _currentVesselMask = aiMask;
    TxtReport.Text += "\n[AI] Segmentation IA utilisée.";
}
else
{
    // Frangi pipeline already in OnShowVesselMaskClick — reuse it
    TxtReport.Text += "\n[Fallback] Filtre de Frangi utilisé (IA non disponible).";
}
```

---

## 6. NASCET Stenosis % — Centerline + Cross-Section Diameter

| | |
|---|---|
| **Task** | Compute the true NASCET stenosis percentage using a 3-D centerline extraction (Dijkstra) and cross-section diameter measurement |
| **Owner** | Person B |
| **Blocked by** | Task 5 — a reliable vessel mask must be available (either AI or Frangi) |
| **Estimated effort** | 3–5 days |
| **Entry point / command** | Create `DeepBridge.Processing/CenterlineExtractor.cs` and `NascentCalculator.cs` |

NASCET formula:

```
Stenosis % = (1 - D_stenosis / D_distal) × 100
```

Where:
- `D_stenosis` = minimum lumen diameter at the narrowest point
- `D_distal`   = normal lumen diameter distal to the stenosis

Implementation steps:
1. Skeletonize `vesselMask` (3D thinning or Dijkstra shortest path)
2. At each centerline voxel, compute cross-section area → diameter
3. Find `D_stenosis` (minimum) and `D_distal` (distal reference)
4. Return stenosis % per side (Left / Right)

---

## 7. Clinical Grading

| | |
|---|---|
| **Task** | Map stenosis % to NASCET clinical grade categories |
| **Owner** | Person B |
| **Blocked by** | Task 6 — NASCET % must be computed |
| **Estimated effort** | 2 hours |
| **Entry point / command** | Add `StenosisGrade` enum and `GetGrade(double stenosisPercent)` method to `StenosisQuantifier.cs` |

NASCET thresholds:

```csharp
public enum StenosisGrade
{
    Normal,     // < 50%
    Mild,       // 50–69%
    Moderate,   // 70–79%
    Severe,     // 80–99%
    Occlusion   // 100%
}
```

---

## 8. Per-Patient JSON Report

| | |
|---|---|
| **Task** | Generate a structured JSON file per patient containing all pipeline results |
| **Owner** | Person A |
| **Blocked by** | Tasks 5 + 7 — AI mask and clinical grade must be ready |
| **Estimated effort** | 1 day |
| **Entry point / command** | Create `DeepBridge.Core/Services/ReportGenerator.cs` |

Required JSON fields:

```json
{
  "patientID": "...",
  "studyDate": "...",
  "pipeline": "AI | Frangi",
  "leftCarotid": {
    "stenosisPercent": 42.5,
    "grade": "Normal",
    "calcificationVoxels": 1240
  },
  "rightCarotid": {
    "stenosisPercent": 78.3,
    "grade": "Moderate",
    "calcificationVoxels": 3100
  },
  "generatedAt": "2026-07-11T12:00:00Z"
}
```

---

## 9. Validation Dashboard: AI vs Manual Annotations

| | |
|---|---|
| **Task** | Build a WPF panel (or standalone Python script) comparing AI segmentation mask against Person D's manual NIfTI annotations, computing Dice, Hausdorff, and precision/recall |
| **Owner** | Person D |
| **Blocked by** | Tasks 3 + 5 — trained AI model and C# integration must be ready |
| **Estimated effort** | 2–3 days |
| **Entry point / command** | |

```bash
# Python validation (fast, no GUI needed)
python scripts/validate_ai_vs_annotations.py \
    --ai_masks_dir    ./output/ai_masks \
    --gt_labels_dir   ./nnUNet_raw/Dataset001_Carotids/labelsTr \
    --output_report   ./output/validation_report.csv
```

Metrics to compute:
- **Dice Similarity Coefficient (DSC)** — target ≥ 0.80
- **Hausdorff Distance 95th percentile (HD95)** — target ≤ 5 mm
- **Precision and Recall** per class (labels 1-4)

---

## 10. Extended xUnit / MSTest Tests for AI Outputs

| | |
|---|---|
| **Task** | Add test coverage for the new AI-phase code: InferenceEngine, hybrid pipeline, NASCET calculator, report generator |
| **Owner** | Person A |
| **Blocked by** | Tasks 5, 6, 8 — the classes under test must exist |
| **Estimated effort** | 1 day |
| **Entry point / command** | Add to `DeepBridge.Tests/` |

Tests to write:

```csharp
// InferenceEngine — model not found → IsModelLoaded() returns false
// InferenceEngine — Predict() returns null when session is null (Frangi fallback is triggered)
// NascentCalculator — known geometry → stenosis % within ±2% tolerance
// StenosisQuantifier — grade boundaries (49.9% = Normal, 50.0% = Mild, 80.0% = Severe)
// ReportGenerator — output JSON has all required fields and valid JSON syntax
// Hybrid pipeline — AI null → vesselMask is not null (Frangi always runs as fallback)
```

---

## Summary Timeline (Optimistic)

| Week | Milestone |
|---|---|
| Week 1 | Annotations complete (Task 1) |
| Week 1–2 | nnU-Net preprocessing + training starts (Tasks 2–3) |
| Week 2 | ONNX export + InferenceEngine wired (Tasks 4–5) |
| Week 3 | NASCET % + clinical grading + JSON report (Tasks 6–8) |
| Week 4 | Validation dashboard + extended tests (Tasks 9–10) |
| End of Week 4 | **Project ready for clinical evaluation** |
