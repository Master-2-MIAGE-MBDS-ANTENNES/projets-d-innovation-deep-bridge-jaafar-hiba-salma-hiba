# DeepBridge — Expected Results Reference

> **For the colleague running the tests on real CTA data.**  
> This document describes what results to expect when testing the DeepBridge pipeline.

---

## 1. Prerequisites

| Requirement | Details |
|---|---|
| OS | Windows 10/11 (WPF requires Windows) |
| .NET SDK | **9.0.x** — download at https://dotnet.microsoft.com/download/dotnet/9.0 |
| DICOM data | CTA carotid series (axial slices, DICOM format, `.dcm`) |
| RAM | ≥ 8 GB recommended for a typical 512×512×400 volume |

---

## 2. How to Run

### A — Run the automated test suite (no DICOM data needed)

```powershell
# In the repo root folder, open PowerShell and run:
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\Run-Tests.ps1
```

### B — Run the WPF application on real data

```powershell
.\Run-DeepBridge.ps1
# Or point directly to a DICOM folder:
.\Run-DeepBridge.ps1 -DicomFolder "C:\Data\Patient01\CTA_Neck"
```

---

## 3. Expected Test Suite Results

Run `.\Run-Tests.ps1`. The output must show:

```
Passed  : 25
Failed  : 0
Skipped : 0
```

### Breakdown by group

| Test Class | # Tests | What is verified |
|---|---|---|
| `FrangiFilterTests` | 10 | Frangi output in [0,1], tube detected, uniform bg → ~0, anisotropic spacing, all-zero volume, single-voxel |
| `CLAHEProcessorTests` | 4 | Flat volume → unchanged, high-contrast bounds preserved, no tile seam artefacts |
| `PlaqueDetectorTests` | 4 | HU 400 sphere detected, HU 129 rejected, HU 801 rejected, morphological closing fills 1-voxel gap |
| `StenosisQuantifierTests` | 5 | 50% constriction → ~50% stenosis, symmetric → 0%, left/right separation, anisotropic mm, full occlusion → 100% |
| `IntegrationTests` | 1 | Full synthetic pipeline under 30 s |

### Key numeric assertions

| Test | Metric | Expected range |
|---|---|---|
| `Frangi_SyntheticTube_Detected` | Max vesselness score in tube region | **> 0.30** |
| `Frangi_UniformBackground_NearZero` | Max score on flat volume | **< 0.05** |
| `Frangi_TubularScoreHigher_Than_BlobScore` | Tube score | **> 0.70** |
| `Frangi_TubularScoreHigher_Than_BlobScore` | Blob score | **< 0.15** |
| `Frangi_Performance_Under60Seconds` | Execution time (64×128×128) | **< 60 s** |
| `Stenosis_SyntheticStraightTube_*` | Reported stenosis % | **50 ± 10 %** |
| `Stenosis_PlaqueOcclusion_100Percent` | Reported stenosis % | **= 100 %** |
| `FullPipeline_*` | Execution time (256×128×128) | **< 30 s** |
| `FullPipeline_*` | Left carotid stenosis | **< 5 %** |
| `FullPipeline_*` | Right carotid stenosis | **25 – 45 %** |

---

## 4. Expected Results on Real CTA Data

When you open a real patient CTA carotid series and click **Run Pipeline**, the results panel should show values in the following ranges. Deviations may indicate data-specific characteristics (e.g., very calcified arteries, poor contrast).

### Processing stages — timing (typical 512×512×400 volume)

| Stage | Expected duration |
|---|---|
| DICOM load | 2 – 10 s |
| CLAHE (slice-by-slice) | 1 – 5 s |
| HU windowing | < 1 s |
| Frangi multi-scale (3 scales) | **10 – 45 s** |
| Plaque detection | 1 – 3 s |
| Stenosis quantification | < 1 s |
| **Total** | **15 – 60 s** |

### Console log — what to look for

```
[VesselnessProcessor] Démarrage du filtre de Frangi...
[Frangi] 3 échelles : 1mm → 3mm
  σ=1,0mm... OK (X.Xs)
  σ=2,0mm... OK (X.Xs)
  σ=3,0mm... OK (X.Xs)
[Frangi] Terminé.
[VesselnessProcessor] Terminé en X.Xs | Max=X.XXX | Voxels>0.5 = XXXX
```

**Good signs:**
- `Max` ≥ 0.30 → at least one vessel was detected
- `Voxels>0.5` between **500 and 50 000** (depends on vessel size and volume)

**Warning signs:**
- `Max` < 0.10 → possible contrast issue or wrong HU windowing
- `Voxels>0.5` > 100 000 → threshold may be too low or volume has artefacts

### Stenosis results panel

| Side | Normal carotid (no disease) | Mild stenosis | Moderate stenosis | Severe stenosis (NASCET) |
|---|---|---|---|---|
| Left / Right | 0 – 5 % | 5 – 30 % | 30 – 70 % | > 70 % |

> **Clinical note:** The NASCET formula used is:  
> `Stenosis% = (1 − MinDiameter / DistalDiameter) × 100`  
> where `MinDiameter` = narrowest detected lumen and `DistalDiameter` = normal distal vessel diameter.

### Plaque detection

| Metric | Healthy patient | Diseased patient |
|---|---|---|
| Total plaque voxels | 0 – 500 | 500 – 20 000+ |
| HU range captured | 130 – 800 HU | 130 – 800 HU |

---

## 5. Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| Build fails on `fo-dicom` | NuGet not restored | Run `dotnet restore` in repo root |
| `Volume too small` exception | DICOM series incomplete | Use full axial series, not a subset |
| `Invalid DICOM spacing` | Missing DICOM tags | Ensure `PixelSpacing` and `SliceThickness` are present |
| Stenosis always 0% | No vessel detected by Frangi | Lower the threshold in Settings (default 0.15) or check contrast bolus timing |
| Right/Left results swapped | Patient positioning | Verify DICOM `ImageOrientationPatient` tag |
| Tests pass but app crashes | WPF / Windows-specific issue | Run on Windows 10/11 with .NET 9 Desktop Runtime |

---

## 6. Files Delivered

| File | Purpose |
|---|---|
| `Run-DeepBridge.ps1` | Builds and launches the WPF app |
| `Run-Tests.ps1` | Runs all 25 unit + integration tests |
| `EXPECTED_RESULTS.md` | This document — reference for expected values |
| `DeepBridge_Project.slnx` | Visual Studio solution |
| `DeepBridge.Processing/` | Core algorithms (CLAHE, Plaque, Stenosis, Frangi) |
| `DeepBridge.Tests/` | Full test suite (MSTest) |

---

*Generated: 2026-06-13 — DeepBridge v1.0 — Carotid CTA Stenosis Pipeline*
