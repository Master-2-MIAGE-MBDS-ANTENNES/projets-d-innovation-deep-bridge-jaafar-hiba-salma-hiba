"""
validate_nnunet_dataset.py
DeepBridge AI — nnU-Net dataset integrity checker.

Usage:
    python validate_nnunet_dataset.py <dataset_root>

Where <dataset_root> contains:
    imagesTr/       — NIfTI images   (*_0000.nii.gz)
    labelsTr/       — NIfTI labels   (*.nii.gz, integer values 0-4)
    dataset.json    — nnU-Net metadata

Requirements: nibabel, numpy  (no GPU, no PyTorch needed)
    pip install nibabel numpy
"""

import os
import sys
import json
import numpy as np

try:
    import nibabel as nib
except ImportError:
    print("[FATAL] nibabel is not installed. Run: pip install nibabel numpy")
    sys.exit(1)

# ─────────────────────────────────────────────────────────────────────────────
# Constants
# ─────────────────────────────────────────────────────────────────────────────

VALID_LABEL_VALUES = {0, 1, 2, 3, 4}   # 0=bg, 1-4=carotid segments

REQUIRED_DATASET_JSON_FIELDS = [
    "name",
    "numTraining",
    "labels",
    "channel_names",
    "file_ending",
]

SPACING_TOLERANCE_MM = 0.01   # mm — acceptable floating-point drift


# ─────────────────────────────────────────────────────────────────────────────
# Helpers
# ─────────────────────────────────────────────────────────────────────────────

def get_case_id(filename: str) -> str:
    """
    Strip nnU-Net suffixes to get the bare case ID.
    'case_001_0000.nii.gz' -> 'case_001'
    'case_001.nii.gz'      -> 'case_001'
    """
    name = filename
    for ext in (".nii.gz", ".nii"):
        if name.endswith(ext):
            name = name[: -len(ext)]
    # Remove _XXXX channel suffix (e.g. _0000)
    if len(name) > 5 and name[-5] == "_" and name[-4:].isdigit():
        name = name[:-5]
    return name


def load_nifti(path: str):
    """Load a NIfTI file and return (data_array, header)."""
    img = nib.load(path)
    data = np.asarray(img.dataobj)
    return data, img.header


def get_voxel_spacing(header) -> tuple:
    """Extract (sz, sy, sx) spacing in mm from a NIfTI header."""
    zooms = header.get_zooms()
    return tuple(float(z) for z in zooms[:3])


def spacings_match(sp1: tuple, sp2: tuple, tol: float = SPACING_TOLERANCE_MM) -> bool:
    if len(sp1) != len(sp2):
        return False
    return all(abs(a - b) <= tol for a, b in zip(sp1, sp2))


# ─────────────────────────────────────────────────────────────────────────────
# Validation steps
# ─────────────────────────────────────────────────────────────────────────────

def validate_dataset_json(dataset_root: str) -> list:
    """
    Check that dataset.json exists and has all required nnU-Net fields.
    Returns a list of error strings (empty list = PASS).
    """
    errors = []
    json_path = os.path.join(dataset_root, "dataset.json")

    if not os.path.isfile(json_path):
        errors.append("MISSING: dataset.json not found at dataset root.")
        return errors

    try:
        with open(json_path, "r", encoding="utf-8") as f:
            meta = json.load(f)
    except json.JSONDecodeError as exc:
        errors.append(f"INVALID JSON: dataset.json cannot be parsed — {exc}")
        return errors

    for field in REQUIRED_DATASET_JSON_FIELDS:
        if field not in meta:
            errors.append(f"MISSING FIELD in dataset.json: '{field}'")

    # Semantic check: numTraining must be a positive integer
    if "numTraining" in meta:
        if not isinstance(meta["numTraining"], int) or meta["numTraining"] <= 0:
            errors.append(
                f"INVALID: dataset.json 'numTraining' must be a positive int "
                f"(got {meta['numTraining']!r})"
            )

    # Semantic check: labels must map string integers to names
    if "labels" in meta:
        labels = meta["labels"]
        if not isinstance(labels, dict):
            errors.append("INVALID: dataset.json 'labels' must be a dict.")
        else:
            for k in labels:
                try:
                    int_key = int(k)
                    if int_key not in VALID_LABEL_VALUES:
                        errors.append(
                            f"UNEXPECTED LABEL in dataset.json: key {k!r} "
                            f"(allowed: {sorted(VALID_LABEL_VALUES)})"
                        )
                except ValueError:
                    errors.append(
                        f"INVALID LABEL KEY in dataset.json: {k!r} is not an integer."
                    )

    return errors


def collect_cases(images_dir: str, labels_dir: str) -> tuple:
    """
    Scan imagesTr/ and labelsTr/ and return two dicts:
        { case_id -> full_path }
    Only .nii.gz and .nii files are considered.
    """
    def scan(folder: str) -> dict:
        result = {}
        if not os.path.isdir(folder):
            return result
        for fname in sorted(os.listdir(folder)):
            if fname.endswith(".nii.gz") or fname.endswith(".nii"):
                cid = get_case_id(fname)
                result[cid] = os.path.join(folder, fname)
        return result

    return scan(images_dir), scan(labels_dir)


def validate_patient(case_id: str, image_path: str, label_path: str) -> list:
    """
    Full per-patient validation.
    Returns a list of error strings (empty list = PASS).
    """
    errors = []

    # ── Load ──────────────────────────────────────────────────────────────
    try:
        img_data, img_hdr = load_nifti(image_path)
    except Exception as exc:
        errors.append(f"  [IMAGE] Cannot load {image_path}: {exc}")
        return errors  # Cannot continue without image

    try:
        lbl_data, lbl_hdr = load_nifti(label_path)
    except Exception as exc:
        errors.append(f"  [LABEL] Cannot load {label_path}: {exc}")
        return errors

    # ── Shape match ───────────────────────────────────────────────────────
    img_shape = img_data.shape[:3]   # ignore channel dim if present
    lbl_shape = lbl_data.shape[:3]

    if img_shape != lbl_shape:
        errors.append(
            f"  [SHAPE] Mismatch — image {img_shape} vs label {lbl_shape}"
        )

    # ── Spacing match ─────────────────────────────────────────────────────
    img_spacing = get_voxel_spacing(img_hdr)
    lbl_spacing = get_voxel_spacing(lbl_hdr)

    if not spacings_match(img_spacing, lbl_spacing):
        errors.append(
            f"  [SPACING] Mismatch — image {img_spacing} mm vs label {lbl_spacing} mm"
        )

    # ── Label value integrity ─────────────────────────────────────────────
    unique_labels = set(int(v) for v in np.unique(lbl_data))
    unexpected = unique_labels - VALID_LABEL_VALUES
    if unexpected:
        errors.append(
            f"  [LABELS] Unexpected values found: {sorted(unexpected)} "
            f"(allowed: {sorted(VALID_LABEL_VALUES)})"
        )

    # ── Non-empty check: label must have at least one annotated voxel ──────
    if not np.any(lbl_data > 0):
        errors.append(
            "  [LABELS] Label mask is entirely background (all zeros). "
            "Annotation appears to be missing."
        )

    return errors


# ─────────────────────────────────────────────────────────────────────────────
# Main report
# ─────────────────────────────────────────────────────────────────────────────

def run(dataset_root: str) -> None:
    print("=" * 70)
    print("  DeepBridge AI — nnU-Net Dataset Validator")
    print(f"  Root: {os.path.abspath(dataset_root)}")
    print("=" * 70)

    if not os.path.isdir(dataset_root):
        print(f"\n[FATAL] Directory not found: {dataset_root}")
        sys.exit(1)

    images_dir = os.path.join(dataset_root, "imagesTr")
    labels_dir = os.path.join(dataset_root, "labelsTr")

    # ── 1. dataset.json ───────────────────────────────────────────────────
    print("\n[1/3] Checking dataset.json ...")
    json_errors = validate_dataset_json(dataset_root)
    if json_errors:
        for err in json_errors:
            print(f"  x {err}")
    else:
        print("  OK dataset.json — all required fields present and valid.")

    # ── 2. Folder existence ───────────────────────────────────────────────
    print("\n[2/3] Checking folder structure ...")
    folder_ok = True
    for folder, name in [(images_dir, "imagesTr"), (labels_dir, "labelsTr")]:
        if not os.path.isdir(folder):
            print(f"  x MISSING folder: {name}/")
            folder_ok = False
        else:
            print(f"  OK {name}/ found.")

    if not folder_ok:
        print("\n[FATAL] Cannot continue — required folders are missing.")
        sys.exit(1)

    # ── 3. Per-patient validation ─────────────────────────────────────────
    print("\n[3/3] Validating patients ...\n")
    image_cases, label_cases = collect_cases(images_dir, labels_dir)

    all_case_ids = sorted(set(image_cases) | set(label_cases))
    if not all_case_ids:
        print("  [WARNING] No NIfTI files found in imagesTr/ or labelsTr/.")

    passed   = 0
    failed   = 0
    orphaned = 0

    for cid in all_case_ids:
        has_image = cid in image_cases
        has_label = cid in label_cases

        if not has_image:
            print(f"  [FAIL] {cid} — ORPHAN LABEL: no corresponding image found.")
            orphaned += 1
            failed += 1
            continue

        if not has_label:
            print(f"  [FAIL] {cid} — MISSING LABEL: image exists but no label found.")
            orphaned += 1
            failed += 1
            continue

        errors = validate_patient(cid, image_cases[cid], label_cases[cid])
        if errors:
            print(f"  [FAIL] {cid}")
            for err in errors:
                print(err)
            failed += 1
        else:
            print(f"  [PASS] {cid}")
            passed += 1

    # ── Summary ───────────────────────────────────────────────────────────
    total = passed + failed
    print("\n" + "=" * 70)
    print("  SUMMARY")
    print("=" * 70)
    print(f"  Total patients checked : {total}")
    print(f"  PASS                   : {passed}")
    print(f"  FAIL                   : {failed}")
    if orphaned:
        print(f"  Orphaned / missing     : {orphaned}")
    print(f"  dataset.json errors    : {len(json_errors)}")

    if failed == 0 and len(json_errors) == 0:
        print("\n  OVERALL: DATASET IS READY FOR nnU-Net TRAINING.")
    else:
        print("\n  OVERALL: DATASET HAS ERRORS — fix before training.")

    print("=" * 70)
    sys.exit(0 if (failed == 0 and len(json_errors) == 0) else 1)


# ─────────────────────────────────────────────────────────────────────────────

if __name__ == "__main__":
    if len(sys.argv) != 2:
        print("Usage: python validate_nnunet_dataset.py <dataset_root>")
        print("Example:")
        print("  python validate_nnunet_dataset.py ./nnUNet_raw/Dataset001_Carotids")
        sys.exit(1)
    run(sys.argv[1])
