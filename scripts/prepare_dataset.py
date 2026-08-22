#!/usr/bin/env python3
"""Build the training dataset for the carotid clinical decision model.

Expected output:
    data/training_dataset.csv
with columns: all extracted features + decision_encoded + is_synthetic
"""

from __future__ import annotations

import csv
import json
import math
import random
from collections import Counter
from pathlib import Path
from statistics import median

from feature_extractor import FEATURE_NAMES, compute_risk_score, extract_features

ROOT = Path(__file__).resolve().parents[1]
DATA_DIR = ROOT / "data"
REPORT_DIR = DATA_DIR / "reports"
CLINICAL_FILE = DATA_DIR / "clinical_decisions.csv"
OUTPUT_FILE = DATA_DIR / "training_dataset.csv"

DECISION_MAP = {"surveillance": 0, "medical": 1, "surgery": 2}


def discover_report_files() -> list[Path]:
    candidates: list[Path] = []
    seen: set[Path] = set()

    search_roots = [REPORT_DIR, ROOT]
    for root in search_roots:
        if root.exists():
            for path in root.rglob("Report_*.json"):
                if path.is_file() and path not in seen:
                    seen.add(path)
                    candidates.append(path)

    return sorted(candidates)


def load_reports_lookup() -> dict[str, dict]:
    reports: dict[str, dict] = {}
    for p in discover_report_files():
        try:
            with p.open("r", encoding="utf-8") as fh:
                data = json.load(fh)
            pid = str(data.get("PatientID") or data.get("patientID") or "").strip()
            if pid:
                reports[pid] = data
            source_file = str(data.get("source_study_name") or data.get("SourceFileName") or "").strip()
            if source_file:
                reports[source_file] = data
        except Exception:
            continue
    return reports


def load_clinical_rows() -> list[dict]:
    if not CLINICAL_FILE.exists():
        return []

    rows: list[dict] = []
    with CLINICAL_FILE.open("r", encoding="utf-8", newline="") as fh:
        reader = csv.DictReader(fh)
        for row in reader:
            patient_id = str(row.get("patient_id", "")).strip()
            if patient_id:
                rows.append(row)
    return rows


def build_real_rows() -> list[dict]:
    clinical_rows = load_clinical_rows()
    reports = load_reports_lookup()
    rows: list[dict] = []
    seen: set[str] = set()

    for clinical_row in clinical_rows:
        patient_id = str(clinical_row.get("patient_id", "")).strip()
        if not patient_id or patient_id in seen:
            continue

        decision = str(clinical_row.get("decision", "")).strip().lower()
        if decision not in DECISION_MAP:
            continue

        source_file = str(clinical_row.get("source_file", "")).strip()
        report = reports.get(patient_id) or reports.get(source_file) or {}

        features = extract_features(report, clinical_row)
        row = {
            "patient_id": patient_id,
            **features,
            "decision": decision,
            "decision_encoded": DECISION_MAP[decision],
            "is_synthetic": 0,
        }
        rows.append(row)
        seen.add(patient_id)

    return rows


def gaussian_noise(value: float, sigma: float) -> float:
    if value == 0:
        return 0.0
    return max(0.0, random.gauss(value, sigma * abs(value)))


def clamp_nascet(value: float) -> float:
    return min(100.0, max(0.0, value))


def synthetic_feature_row(index: int, base_stats: dict[str, float], symptomatic: int, age: int, sex_encoded: int, hypertension: int, diabetes: int, smoking: int, nascet_value: float) -> dict:
    left_common = clamp_nascet(nascet_value * random.uniform(0.8, 1.1))
    right_common = clamp_nascet(nascet_value * random.uniform(0.7, 1.0))
    left_internal = clamp_nascet(nascet_value * random.uniform(0.9, 1.2))
    right_internal = clamp_nascet(nascet_value * random.uniform(0.8, 1.1))
    nascet_max = max(left_common, right_common, left_internal, right_internal)
    nascet_mean = (left_common + right_common + left_internal + right_internal) / 4.0

    left_vol = max(150.0, random.uniform(200.0, 1200.0))
    right_vol = max(150.0, random.uniform(200.0, 1200.0))
    total_vol = left_vol + right_vol
    vol_asym = abs(left_vol - right_vol) / total_vol * 100.0 if total_vol > 0 else 0.0

    density_mean = base_stats.get("calc_density_mean_hu", 60.0) * random.uniform(0.8, 1.2)
    density_max = base_stats.get("calc_density_max_hu", 150.0) * random.uniform(0.8, 1.3)

    if nascet_value >= 50:
        decision = "surgery" if symptomatic == 1 else "medical"
    else:
        decision = "surveillance"

    features = {
        "nascet_left_common": left_common,
        "nascet_right_common": right_common,
        "nascet_left_internal": left_internal,
        "nascet_right_internal": right_internal,
        "nascet_max": nascet_max,
        "nascet_mean": nascet_mean,
        "nascet_asymmetry": abs(left_internal - right_internal),
        "calc_vol_left_mm3": left_vol,
        "calc_vol_right_mm3": right_vol,
        "calc_vol_total_mm3": total_vol,
        "calc_vol_asymmetry": vol_asym,
        "calc_density_mean_hu": density_mean,
        "calc_density_max_hu": density_max,
        "grade_max_encoded": 4 if nascet_max >= 90 else 3 if nascet_max >= 70 else 2 if nascet_max >= 50 else 1 if nascet_max >= 30 else 0,
        "bilateral_severe": 1 if left_internal >= 70 and right_internal >= 70 else 0,
        "symptomatic": float(symptomatic),
        "age": float(age),
        "sex_encoded": float(sex_encoded),
        "hypertension": float(hypertension),
        "diabetes": float(diabetes),
        "smoking": float(smoking),
    }
    features["risk_score"] = compute_risk_score(features)

    continuous_keys = {
        "nascet_left_common",
        "nascet_right_common",
        "nascet_left_internal",
        "nascet_right_internal",
        "calc_vol_left_mm3",
        "calc_vol_right_mm3",
        "calc_density_mean_hu",
        "calc_density_max_hu",
    }
    for key, value in list(features.items()):
        if key not in continuous_keys:
            continue
        if isinstance(value, (int, float)):
            features[key] = gaussian_noise(float(value), 0.05)

    for key in ("nascet_left_common", "nascet_right_common", "nascet_left_internal", "nascet_right_internal"):
        features[key] = clamp_nascet(features[key])
    features["nascet_max"] = max(features[key] for key in ("nascet_left_common", "nascet_right_common", "nascet_left_internal", "nascet_right_internal"))
    features["nascet_mean"] = sum(features[key] for key in ("nascet_left_common", "nascet_right_common", "nascet_left_internal", "nascet_right_internal")) / 4.0
    features["nascet_asymmetry"] = abs(features["nascet_left_internal"] - features["nascet_right_internal"])
    features["bilateral_severe"] = int(features["nascet_left_internal"] >= 70 and features["nascet_right_internal"] >= 70)
    features["grade_max_encoded"] = 4 if features["nascet_max"] >= 90 else 3 if features["nascet_max"] >= 70 else 2 if features["nascet_max"] >= 50 else 1 if features["nascet_max"] >= 30 else 0
    features["risk_score"] = compute_risk_score(features)
    features["patient_id"] = f"SYN_{index:03d}"
    features["decision"] = decision
    features["decision_encoded"] = DECISION_MAP[decision]
    features["is_synthetic"] = 1
    return features


def generate_synthetic_rows(count: int, base_stats: dict[str, float]) -> list[dict]:
    rows: list[dict] = []
    random.seed(42)

    for i in range(count):
        symptomatic = random.randint(0, 1)
        sex_encoded = random.randint(0, 1)
        hypertension = random.randint(0, 1)
        diabetes = random.randint(0, 1)
        smoking = random.randint(0, 1)
        age = random.randint(45, 82)

        base_nascet = random.uniform(15, 90)
        if symptomatic == 1 and random.random() < 0.6:
            base_nascet += 15
        if hypertension:
            base_nascet += 5
        if diabetes:
            base_nascet += 4
        if smoking:
            base_nascet += 3

        if base_nascet >= 70:
            decision = "surgery" if symptomatic else "medical"
        elif base_nascet >= 50:
            decision = "surgery" if symptomatic else "medical"
        else:
            decision = "surveillance"

        row = synthetic_feature_row(
            index=i + 1,
            base_stats=base_stats,
            symptomatic=symptomatic,
            age=age,
            sex_encoded=sex_encoded,
            hypertension=hypertension,
            diabetes=diabetes,
            smoking=smoking,
            nascet_value=base_nascet,
        )
        row["decision"] = decision
        row["decision_encoded"] = DECISION_MAP[decision]
        rows.append(row)

    return rows


def fill_missing_values(rows: list[dict]) -> list[dict]:
    col_values: dict[str, list[float]] = {}
    feature_cols = FEATURE_NAMES + ["decision_encoded", "is_synthetic"]

    for row in rows:
        for key in feature_cols:
            if key not in row:
                continue
            value = row.get(key)
            if value is None or value == "":
                continue
            try:
                float_val = float(value)
            except (TypeError, ValueError):
                continue
            col_values.setdefault(key, []).append(float_val)

    medians = {k: median(v) if v else 0.0 for k, v in col_values.items()}

    for row in rows:
        for key in feature_cols:
            value = row.get(key)
            if value is None or value == "":
                row[key] = medians.get(key, 0.0)
                continue
            try:
                float(value)
            except (TypeError, ValueError):
                row[key] = medians.get(key, 0.0)
    return rows


def build_dataset() -> list[dict]:
    real_rows = build_real_rows()

    # Generate synthetic rows to provide balanced representation of surveillance and medical classes
    base_stats = {}
    if real_rows:
        for feature_name in FEATURE_NAMES:
            values = [float(r.get(feature_name, 0.0)) for r in real_rows if feature_name in r and r.get(feature_name) is not None]
            if values:
                base_stats[feature_name] = median(values)
    else:
        base_stats = {
            "calc_density_mean_hu": 45.0,
            "calc_density_max_hu": 120.0,
        }
    
    synthetic_rows = generate_synthetic_rows(200, base_stats)
    rows = real_rows + synthetic_rows

    rows = fill_missing_values(rows)
    return rows


def write_dataset(rows: list[dict]):
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    feature_order = FEATURE_NAMES + ["decision_encoded", "is_synthetic"]
    with OUTPUT_FILE.open("w", newline="", encoding="utf-8") as fh:
        writer = csv.DictWriter(fh, fieldnames=["patient_id", *feature_order])
        writer.writeheader()
        for row in rows:
            record = {"patient_id": row.get("patient_id", "")}
            for key in feature_order:
                value = row.get(key, 0.0)
                if isinstance(value, float) and math.isnan(value):
                    value = 0.0
                record[key] = value
            writer.writerow(record)


def print_summary(rows: list[dict]):
    class_counts = Counter(int(row.get("decision_encoded", 0)) for row in rows)
    real_count = sum(1 for r in rows if r.get("is_synthetic") == 0)
    syn_count = sum(1 for r in rows if r.get("is_synthetic") == 1)
    total = len(rows)
    print(f"Dataset shape: {total} patients x {len(FEATURE_NAMES) + 2} columns")
    print(f"  - Real patients: {real_count}")
    print(f"  - Synthetic patients: {syn_count}")
    print("Class counts (0=Surveillance, 1=Medical, 2=Surgery):", dict(sorted(class_counts.items())))
    if total > 0:
        counts = list(class_counts.values())
        max_count = max(counts) if counts else 0
        min_count = min(counts) if counts else 0
        if min_count > 0 and max_count / min_count > 4.0:
            print("Warning: class imbalance exceeds 80/20 threshold.")

    print("First 3 real rows:")
    for row in [r for r in rows if r.get("is_synthetic") == 0][:3]:
        print(row)


if __name__ == "__main__":
    rows = build_dataset()
    write_dataset(rows)
    print_summary(rows)
    print(f"Saved dataset to: {OUTPUT_FILE}")
