#!/usr/bin/env python3
"""DeepBridge AI - Clinical Predictor Model Validation Script.

Loads clinical_predictor.onnx and clinical_predictor_metadata.json,
processes real patient reports from data/reports/ paired with data/clinical_decisions.csv,
executes ONNX inference, computes accuracy, flags dangerous misclassifications,
prints a colored validation report, and exports data/validation_report.json.
"""

from __future__ import annotations

import csv
import datetime
import json
import os
import sys
from pathlib import Path

import numpy as np
import onnxruntime as ort

# Add scripts directory to sys.path
sys.path.insert(0, str(Path(__file__).resolve().parent))
from feature_extractor import extract_features, features_to_array

# ANSI Color constants for terminal formatting
COLOR_RESET = "\033[0m"
COLOR_YELLOW = "\033[93m"
COLOR_RED = "\033[91m"
COLOR_GREEN = "\033[92m"

CLASS_LABELS = ["surveillance", "medical", "surgery"]


def find_patient_report(patient_id: str, search_dirs: list[Path]) -> Path | None:
    """Locate a patient report JSON file by exact path or wildcard search."""
    # 1. Exact match filename
    for base_dir in search_dirs:
        exact_file = base_dir / f"{patient_id}.json"
        if exact_file.is_file():
            return exact_file

    # 2. Glob pattern Report_<patient_id>_*.json or *<patient_id>*.json
    for base_dir in search_dirs:
        if not base_dir.exists():
            continue
        matches = list(base_dir.rglob(f"Report_{patient_id}_*.json"))
        if not matches:
            matches = list(base_dir.rglob(f"*{patient_id}*.json"))
        if matches:
            return sorted(matches)[0]

    return None


def parse_probabilities(raw_proba: float | list | dict | np.ndarray) -> tuple[float, float, float]:
    """Safely extract probabilities for surveillance (0), medical (1), and surgery (2)."""
    if isinstance(raw_proba, (list, np.ndarray)) and len(raw_proba) > 0:
        first = raw_proba[0]
        if isinstance(first, dict):
            return float(first.get(0, 0.0)), float(first.get(1, 0.0)), float(first.get(2, 0.0))
        if isinstance(first, (list, np.ndarray)) and len(first) >= 3:
            return float(first[0]), float(first[1]), float(first[2])
    if isinstance(raw_proba, dict):
        return float(raw_proba.get(0, 0.0)), float(raw_proba.get(1, 0.0)), float(raw_proba.get(2, 0.0))
    return 0.0, 0.0, 0.0


def main() -> None:
    root_dir = Path(__file__).resolve().parents[1]

    # ----------------------------------------------------
    # STEP 1 - Load model and metadata
    # ----------------------------------------------------
    metadata_path = root_dir / "models" / "clinical_predictor_metadata.json"
    onnx_path = root_dir / "models" / "clinical_predictor.onnx"

    if not metadata_path.exists():
        raise FileNotFoundError(f"Metadata file not found at {metadata_path}")
    if not onnx_path.exists():
        raise FileNotFoundError(f"ONNX model file not found at {onnx_path}")

    with metadata_path.open("r", encoding="utf-8") as fh:
        metadata = json.load(fh)

    sess = ort.InferenceSession(str(onnx_path))

    input_tensor_name = metadata.get("input_tensor_name") or sess.get_inputs()[0].name
    output_label_name = metadata.get("output_label_tensor_name") or sess.get_outputs()[0].name
    output_proba_name = metadata.get("output_proba_tensor_name") or (
        sess.get_outputs()[1].name if len(sess.get_outputs()) > 1 else sess.get_outputs()[0].name
    )

    model_type = metadata.get("model_type", "Unknown")
    training_date = metadata.get("training_date", "Unknown")
    feature_names = metadata.get("feature_names", [])

    print(f"[STEP 1] Model loaded: {model_type} trained on {training_date}")

    # ----------------------------------------------------
    # STEP 2 - Load clinical decisions
    # ----------------------------------------------------
    clinical_csv_path = root_dir / "data" / "clinical_decisions.csv"
    if not clinical_csv_path.exists():
        raise FileNotFoundError(f"Clinical decisions file not found at {clinical_csv_path}")

    clinical_rows: list[dict] = []
    with clinical_csv_path.open("r", encoding="utf-8", newline="") as fh:
        reader = csv.DictReader(fh)
        for row in reader:
            patient_id = str(row.get("patient_id", "")).strip()
            decision = str(row.get("decision", "")).strip().lower()
            if patient_id and decision:
                clinical_rows.append(row)

    print(f"[STEP 2] Found {len(clinical_rows)} patients with known clinical decisions")

    # ----------------------------------------------------
    # STEP 3 - Run inference per patient
    # ----------------------------------------------------
    reports_dir = root_dir / "data" / "reports"
    search_dirs = [reports_dir, root_dir / "data", root_dir]

    patient_results: list[dict] = []

    for clinical_row in clinical_rows:
        patient_id = str(clinical_row.get("patient_id", "")).strip()
        actual_decision = str(clinical_row.get("decision", "")).strip().lower()

        report_file = find_patient_report(patient_id, search_dirs)
        if not report_file:
            print(f"Warning: Report file not found for patient {patient_id}; skipping.")
            continue

        try:
            with report_file.open("r", encoding="utf-8") as fh:
                json_report = json.load(fh)
        except Exception as err:
            print(f"Warning: Failed to load report JSON for patient {patient_id} ({err}); skipping.")
            continue

        # Extract features and convert to 1x22 float32 array
        features_dict = extract_features(json_report, clinical_row)
        feat_array = features_to_array(features_dict, feature_names).reshape(1, -1).astype(np.float32)

        # Run ONNX inference
        raw_label = sess.run([output_label_name], {input_tensor_name: feat_array})[0]
        raw_proba = sess.run([output_proba_name], {input_tensor_name: feat_array})[0]

        predicted_idx = int(np.array(raw_label).ravel()[0])
        predicted_class = CLASS_LABELS[predicted_idx] if 0 <= predicted_idx < len(CLASS_LABELS) else str(predicted_idx)

        prob_surv, prob_med, prob_surg = parse_probabilities(raw_proba)
        confidence = float(max([prob_surv, prob_med, prob_surg]))

        correct = (predicted_class == actual_decision)
        is_dangerous_fp = (predicted_class == "surgery" and actual_decision == "surveillance")
        is_dangerous_fn = (predicted_class == "surveillance" and actual_decision == "surgery")

        patient_results.append({
            "patient_id": patient_id,
            "predicted": predicted_class,
            "actual": actual_decision,
            "confidence": round(confidence, 4),
            "prob_surveillance": round(prob_surv, 4),
            "prob_medical": round(prob_med, 4),
            "prob_surgery": round(prob_surg, 4),
            "correct": correct,
            "is_dangerous_fp": is_dangerous_fp,
            "is_dangerous_fn": is_dangerous_fn,
        })

    # Ensure stdout handles UTF-8 on Windows consoles
    if sys.platform == "win32" and hasattr(sys.stdout, "reconfigure"):
        try:
            sys.stdout.reconfigure(encoding="utf-8")
        except Exception:
            pass

    # ----------------------------------------------------
    # STEP 4 - Print results table
    # ----------------------------------------------------
    print("\n[STEP 4] Patient Validation Results:")
    print(f"{'patient_id':<12} | {'predicted':<12} | {'actual':<12} | {'confidence':<10} | {'correct':<7} | {'danger':<18}")
    print("-" * 80)

    for r in patient_results:
        pid = r["patient_id"]
        pred = r["predicted"]
        act = r["actual"]
        conf = f"{r['confidence']:.2f}"
        corr_symbol = "[OK]" if r["correct"] else "[X]"

        danger_str = ""
        color_code = COLOR_RESET

        if r["is_dangerous_fp"]:
            danger_str = "! DANGEROUS FP"
            color_code = COLOR_RED
        elif r["is_dangerous_fn"]:
            danger_str = "! DANGEROUS FN"
            color_code = COLOR_RED
        elif not r["correct"]:
            color_code = COLOR_YELLOW

        row_text = f"{pid:<12} | {pred:<12} | {act:<12} | {conf:<10} | {corr_symbol:<7} | {danger_str}"
        print(f"{color_code}{row_text}{COLOR_RESET}")

    # ----------------------------------------------------
    # STEP 5 - Print summary
    # ----------------------------------------------------
    total_val = len(patient_results)
    correct_count = sum(1 for r in patient_results if r["correct"])
    accuracy = (correct_count / total_val * 100.0) if total_val > 0 else 0.0

    dangerous_fp_count = sum(1 for r in patient_results if r["is_dangerous_fp"])
    dangerous_fn_count = sum(1 for r in patient_results if r["is_dangerous_fn"])

    # Per-class accuracy computation
    per_class_acc = {}
    for cls in CLASS_LABELS:
        cls_patients = [r for r in patient_results if r["actual"] == cls]
        if cls_patients:
            cls_correct = sum(1 for r in cls_patients if r["correct"])
            per_class_acc[cls] = round(cls_correct / len(cls_patients) * 100.0, 2)
        else:
            per_class_acc[cls] = 0.0

    print("\n[STEP 5] Validation Summary:")
    print(f"- Total patients validated: {total_val}")
    print(f"- Correct predictions: {correct_count}/{total_val} ({accuracy:.2f}%)")
    print(f"- Dangerous false positives (surgery -> surveillance): {dangerous_fp_count}")
    print(f"- Dangerous false negatives (surveillance -> surgery): {dangerous_fn_count}")
    print(
        f"- Per-class accuracy: surveillance {per_class_acc.get('surveillance', 0.0):.2f}%, "
        f"medical {per_class_acc.get('medical', 0.0):.2f}%, "
        f"surgery {per_class_acc.get('surgery', 0.0):.2f}%"
    )

    # ----------------------------------------------------
    # STEP 6 - Save validation_report.json
    # ----------------------------------------------------
    report_json = {
        "validation_date": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "model_type": model_type,
        "total_patients": total_val,
        "correct_predictions": correct_count,
        "accuracy": round(accuracy / 100.0, 4),
        "dangerous_false_positives": dangerous_fp_count,
        "dangerous_false_negatives": dangerous_fn_count,
        "per_class_accuracy": {
            k: round(v / 100.0, 4) for k, v in per_class_acc.items()
        },
        "patients": patient_results,
        "disclaimer": "This validation is for research purposes only.",
    }

    out_report_path = root_dir / "data" / "validation_report.json"
    out_report_path.parent.mkdir(parents=True, exist_ok=True)
    with out_report_path.open("w", encoding="utf-8") as fh:
        json.dump(report_json, fh, indent=2)

    print(f"\n[STEP 6] Saved validation report to {out_report_path}")


if __name__ == "__main__":
    main()
