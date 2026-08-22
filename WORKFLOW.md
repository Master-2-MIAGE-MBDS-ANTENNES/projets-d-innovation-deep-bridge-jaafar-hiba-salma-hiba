# DeepBridge Workflow

This document describes the current end-to-end workflow for loading a patient, processing the CT study, generating reports, and preparing data for the clinical model.

## 1. Load A Patient

DeepBridge supports two input modes:

### DICOM folder

Use **Charger DICOM** and select the folder containing the study files. The loader scans files recursively, keeps valid DICOM images, removes non-image objects and localizers, selects the main series, sorts slices by physical Z position, and converts pixel values to Hounsfield Units (HU).

### CAB archive

Use **Charger un fichier CAB** and select the original `.cab` file. The application extracts the archive automatically to a temporary DeepBridge folder and then sends the extracted files through the same DICOM loader. Manual extraction and copying are not required.

The original source name is preserved:

```text
source_study_name = CAB filename without .cab
```

For example:

```text
SF103E8_10.241.3.232_20210118173228207_CT_SR
```

The temporary extraction folder is only an internal implementation detail.

## 2. Quality Checks

During loading, the application checks:

- number of files found
- valid DICOM files
- image versus non-image objects
- localizer/scout slices
- multiple series
- slice spacing and missing gaps
- pixel spacing and slice geometry
- HU conversion

The QA report is saved as `qa_report.json` in the selected study directory. For a CAB input, it is saved beside the CAB file, not inside the CAB archive.

## 3. Choose And Apply Processing

The vascular processing controls include:

- Median 3D filter
- Gaussian filter
- minimum and maximum HU thresholds
- tissue presets

The Gaussian and median filters are preprocessing filters. They do not perform AI segmentation.

When processing is applied:

1. The application tries the ONNX AI model if it is available.
2. If the model is missing or inference fails, the application uses the classical Frangi vesselness pipeline.
3. A vessel mask is generated.
4. Plaque/calcification detection is executed.
5. Centerlines and stenosis measurements are calculated.
6. The report JSON is generated.

The current reports may show:

```json
"UsedAIPipeline": false
```

This means the ONNX model was not used and the Frangi fallback was used.

## 4. NASCET Measurement

For each detected side, the report contains:

- side
- minimum diameter
- reference diameter
- stenosis percentage
- clinical grade

The calculation is based on:

```text
Stenosis % = (1 - minimum diameter / reference diameter) * 100
```

The current decision mapping is:

| Maximum stenosis | Derived decision |
|---|---|
| less than 50% | surveillance |
| 50% to 79.99% | medical |
| 80% or more | surgery |

The decision is derived from the maximum stenosis finding in the report. It is not a prediction from the clinical AI model.

Important: the classical Frangi/NASCET result is a technical decision-support result and must be clinically validated. A value near 90% for every real patient is a reason to review the vessel mask and diameter measurement rather than assuming every patient requires surgery.

## 5. Report JSON

Reports are generated after processing, not immediately when the patient is loaded.

Reports are stored in:

```text
data/reports/
```

A report contains:

- `PatientID`
- `source_study_name`: original folder or CAB source name
- `generated_report_file`: generated JSON filename
- `UsedAIPipeline`
- scan geometry
- `StenosisFindings`
- `derived_decision`
- optional `clinical_prediction`

Example:

```json
{
  "PatientID": "1351653614",
  "source_study_name": "SF103E8_10.241.3.232_20210118173228207_CT_SR",
  "generated_report_file": "Report_1351653614_20260821_122459.json",
  "derived_decision": "surgery",
  "clinical_prediction": null
}
```

`clinical_prediction: null` means that the trained clinical predictor model is not installed yet. It does not mean that report generation failed.

## 6. Clinical Decision CSV

### Difference Between The Two CSV Files

`clinical_decisions.csv` is the clinical source table. It keeps the patient metadata and the human-readable decision:

```text
patient_id,symptomatic,age,sex,hypertension,diabetes,smoking,source_file,decision
```

It answers: **what clinical information and decision belong to this patient?**

`training_dataset.csv` is the machine-learning table. It combines report measurements and clinical metadata into numeric features such as NASCET summaries, grades, risk score, and encoded labels.

It answers: **which numeric features should be given to the model to learn the decision?**

The two files are connected in this order:

```text
JSON report + clinical_decisions.csv
                    |
                    v
          scripts/prepare_dataset.py
                    |
                    v
          data/training_dataset.csv
```

The decision encoding is:

```text
0 = surveillance
1 = medical
2 = surgery
```

The `is_synthetic` field is:

```text
0 = real patient row
1 = generated test row
```

Synthetic rows are useful for testing the pipeline, but they are not real clinical evidence and must not be presented as real patients.

The preparation script is:

```text
scripts/prepare_clinical_dataset.py
```

Run it from the repository root:

```powershell
C:/Python314/python.exe scripts/prepare_clinical_dataset.py
```

This command reads the JSON reports and clinical metadata, then refreshes `data/clinical_decisions.csv`. It does not train a model.

It reads:

- reports from `data/reports/`
- clinical metadata from `data/BaseCarotideAnonymisee.xlsx` when available
- existing CSV information when applicable

It writes:

```text
data/clinical_decisions.csv
```

The `source_file` column must contain the original source study or CAB basename, not the generated JSON filename.

The report-derived decision comes from `StenosisFindings`. Clinical metadata such as age, sex, symptoms, hypertension, diabetes, and smoking must come from a real clinical source. Missing metadata must not be replaced with invented clinical values.

## 7. Training Dataset

The training dataset is generated with:

```powershell
C:/Python314/python.exe scripts/prepare_dataset.py
```

Run this command after refreshing `clinical_decisions.csv`. It rebuilds `data/training_dataset.csv` from the available reports and clinical rows. It does not create new patient reports.

### Complete Refresh Commands

From the repository root, run these commands in order:

```powershell
# 1. Import reports and refresh the clinical decision table
C:/Python314/python.exe scripts/prepare_clinical_dataset.py

# 2. Convert clinical data and report measurements into model features
C:/Python314/python.exe scripts/prepare_dataset.py
```

The application automatically creates/copies a new report and updates the clinical table after processing a patient. Run the two commands above when you want to rebuild both CSV files from the current reports.

Output:

```text
data/training_dataset.csv
```

The feature columns include:

- NASCET values and summaries
- calcification/plaque volume and density when present
- grade and bilateral severity indicators
- clinical features
- risk score
- encoded decision
- synthetic-row marker

Encoding:

| Field | Values |
|---|---|
| `decision_encoded` | `0 = surveillance`, `1 = medical`, `2 = surgery` |
| `sex_encoded` | binary encoding defined by the feature extractor |
| `grade_max_encoded` | `0 = normal` through `4 = occlusion` |
| `is_synthetic` | `0 = real row`, `1 = synthetic row` |

Synthetic rows are for pipeline testing only. They must not be presented as real patient data or used as validated clinical evidence. Before model training, confirm how many rows are real and whether their labels are clinically verified.

## 8. Validation Commands

### Build the application

```powershell
dotnet build DeepBridge/DeepBridge.csproj --no-restore
```

### Run tests

```powershell
dotnet test DeepBridge.Tests/DeepBridge.Tests.csproj --verbosity normal
```

### Validate feature extraction

```powershell
C:/Python314/python.exe -c "import sys; sys.path.insert(0, 'scripts'); from feature_extractor import FEATURE_NAMES; print(len(FEATURE_NAMES))"
```

### Validate generated dataset fields

Check that:

- NASCET values are between 0 and 100
- binary fields contain only 0 or 1
- grades are integers from 0 to 4
- decisions are only 0, 1, or 2
- synthetic rows are marked with `is_synthetic=1`

## 9. Handoff To Person A And Person C

The code and data workflow can be handed over, but real-data validation still requires access to the original CAB/DICOM studies.

Person A and Person C need:

- the original CAB/DICOM files through an approved secure location
- generated reports from `data/reports/`
- the clinical metadata workbook, if permitted
- `clinical_decisions.csv`
- `training_dataset.csv`
- this workflow document

Their next work should be:

1. Validate Frangi vessel masks against the real studies.
2. Investigate why some classical NASCET values are consistently very high.
3. Complete or verify clinical metadata matching.
4. Finish annotations and train the nnU-Net model.
5. Export and integrate the ONNX model.
6. Evaluate the clinical predictor only on clinically verified labels.

## 10. Current Limitations

- The clinical predictor model is not available yet.
- The current Frangi/NASCET measurements require clinical validation.
- Some reports do not identify common versus internal carotid segments, so missing segment fields must not be interpreted as zero stenosis.
- Synthetic training rows are not a substitute for real labeled patients.
- The generated report is a decision-support artifact, not a medical diagnosis.
