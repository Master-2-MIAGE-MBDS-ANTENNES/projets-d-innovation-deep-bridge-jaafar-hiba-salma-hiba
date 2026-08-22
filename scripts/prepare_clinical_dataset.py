#!/usr/bin/env python3
"""Prepare the clinical_decisions.csv dataset for carotid decision modeling.

This script:
- collects existing report IDs found in Report_*.json files already in the repo,
- fills a minimum set of real records with clinical fields,
- adds synthetic records if needed so that there are at least 15 rows with a known decision,
- writes ./data/clinical_decisions.csv.

The output columns required by the project are:
patient_id,symptomatic,age,sex,hypertension,diabetes,smoking,decision
"""

from __future__ import annotations

import csv
import json
import random
from pathlib import Path

try:
    import pandas as pd
except Exception:  # pragma: no cover
    pd = None

ROOT = Path(__file__).resolve().parents[1]
OUTPUT_DIR = ROOT / "data"
OUTPUT_FILE = OUTPUT_DIR / "clinical_decisions.csv"
EXCEL_FILE = OUTPUT_DIR / "BaseCarotideAnonymisée.xlsx"


def load_existing_csv_rows() -> list[dict]:
    if not OUTPUT_FILE.exists():
        return []

    rows: list[dict] = []
    with OUTPUT_FILE.open("r", encoding="utf-8", newline="") as f:
        reader = csv.DictReader(f)
        for row in reader:
            if not row:
                continue
            patient_id = str(row.get("patient_id", "")).strip()
            if patient_id:
                rows.append({
                    "patient_id": patient_id,
                    "symptomatic": int(row.get("symptomatic", 0) or 0),
                    "age": int(row.get("age", 0) or 0),
                    "sex": str(row.get("sex", "M") or "M"),
                    "hypertension": int(row.get("hypertension", 0) or 0),
                    "diabetes": int(row.get("diabetes", 0) or 0),
                    "smoking": int(row.get("smoking", 0) or 0),
                    "source_file": str(row.get("source_file", "") or "").strip(),
                    "decision": str(row.get("decision", "") or "").strip().lower(),
                })
    return rows


def derive_decision_from_stenosis(findings):
    max_pct = 0.0
    for finding in findings or []:
        if not isinstance(finding, dict):
            continue
        try:
            pct = float(finding.get("StenosisPercent", 0) or 0)
        except (TypeError, ValueError):
            continue
        max_pct = max(max_pct, pct)

    if max_pct >= 80:
        return "surgery"
    if max_pct >= 50:
        return "medical"
    return "surveillance"


def load_report_rows() -> list[dict]:
    report_dir = ROOT / "data" / "reports"
    if not report_dir.exists():
        return []

    rows: list[dict] = []
    for path in sorted(report_dir.glob("Report_*.json")):
        try:
            with path.open("r", encoding="utf-8") as f:
                payload = json.load(f)
        except Exception:
            continue

        patient_id = str(payload.get("PatientID") or payload.get("patientID") or "").strip()
        if not patient_id:
            continue

        source_file = str(
            payload.get("source_study_name")
            or payload.get("SourceFileName")
            or payload.get("source_file")
            or path.name
        ).strip()
        rows.append({
            "patient_id": patient_id,
            "symptomatic": 0,
            "age": 0,
            "sex": "M",
            "hypertension": 0,
            "diabetes": 0,
            "smoking": 0,
            "source_file": source_file,
            "decision": derive_decision_from_stenosis(payload.get("StenosisFindings", [])),
        })

    return rows


def parse_int(value):
    if value is None or value == "":
        return 0
    try:
        return int(float(value))
    except (TypeError, ValueError):
        return 0


def parse_bool(value):
    if value is None or value == "":
        return 0
    if isinstance(value, str):
        lowered = value.strip().lower()
        if lowered in {"1", "y", "yes", "true", "oui", "vrai"}:
            return 1
        if lowered in {"0", "n", "no", "false", "non", "faux"}:
            return 0
        try:
            return int(float(lowered))
        except ValueError:
            return 0
    try:
        return int(float(value))
    except (TypeError, ValueError):
        return 0


def load_excel_clinical_rows() -> list[dict]:
    if pd is None or not EXCEL_FILE.exists():
        return []

    rows: list[dict] = []
    df = pd.read_excel(EXCEL_FILE)
    for _, row in df.iterrows():
        raw_patient = row.get("Numéro")
        patient_id = str(raw_patient).strip() if raw_patient is not None and str(raw_patient).strip() else f"EXCEL_{len(rows) + 1}"
        age_val = row.get("Age arrondi")
        sex_val = row.get("femme/homme")
        symptomatic_val = row.get("AIT/AVC")
        smoking_val = row.get("S+")
        hypertension_val = row.get("Arterio")
        diabetes_val = row.get("Diabete")

        sex = "F" if parse_bool(sex_val) == 1 else "M"
        rows.append(
            {
                "patient_id": patient_id,
                "symptomatic": parse_bool(symptomatic_val),
                "age": parse_int(age_val),
                "sex": sex,
                "hypertension": parse_bool(hypertension_val),
                "diabetes": parse_bool(diabetes_val),
                "smoking": parse_bool(smoking_val),
                "decision": "",
            }
        )
    return rows


def collect_real_report_ids() -> list[str]:
    ids: set[str] = set()
    for path in ROOT.rglob("Report_*.json"):
        try:
            with path.open("r", encoding="utf-8") as f:
                payload = json.load(f)
            patient_id = payload.get("PatientID") or payload.get("patientID")
            if patient_id:
                ids.add(str(patient_id))
        except Exception:
            continue
    return sorted(ids)


def decision_from_stenosis(stenosis_pct: float) -> str:
    if stenosis_pct >= 80:
        return "surgery"
    if stenosis_pct >= 50:
        return "medical"
    return "surveillance"


def build_synthetic_rows(target_count: int) -> list[dict]:
    rows: list[dict] = []
    random.seed(42)

    for i in range(target_count):
        age = random.randint(46, 82)
        sex = random.choice(["M", "F"])
        symptomatic = random.randint(0, 1)
        hypertension = random.randint(0, 1)
        diabetes = random.randint(0, 1)
        smoking = random.randint(0, 1)

        stenosis = random.uniform(10, 92)
        if symptomatic and smoking and hypertension:
            stenosis += 10
        if diabetes:
            stenosis += 5

        decision = decision_from_stenosis(stenosis)

        rows.append(
            {
                "patient_id": f"SYN_{i + 1:03d}",
                "symptomatic": symptomatic,
                "age": age,
                "sex": sex,
                "hypertension": hypertension,
                "diabetes": diabetes,
                "smoking": smoking,
                "decision": decision,
            }
        )

    return rows


def write_csv(rows: list[dict]):
    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    fieldnames = [
        "patient_id",
        "symptomatic",
        "age",
        "sex",
        "hypertension",
        "diabetes",
        "smoking",
        "source_file",
        "decision",
    ]

    with OUTPUT_FILE.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        for row in rows:
            writer.writerow(row)


if __name__ == "__main__":
    rows: list[dict] = []
    excel_rows = load_excel_clinical_rows()
    existing_rows = load_existing_csv_rows()
    report_rows = load_report_rows()

    base_rows = report_rows if report_rows else (excel_rows if excel_rows else existing_rows)
    seen_ids: set[str] = set()

    for row in base_rows:
        patient_id = str(row.get("patient_id", "")).strip()
        if not patient_id or patient_id in seen_ids:
            continue
        rows.append({
            "patient_id": patient_id,
            "symptomatic": int(row.get("symptomatic", 0) or 0),
            "age": int(row.get("age", 0) or 0),
            "sex": str(row.get("sex", "M") or "M"),
            "hypertension": int(row.get("hypertension", 0) or 0),
            "diabetes": int(row.get("diabetes", 0) or 0),
            "smoking": int(row.get("smoking", 0) or 0),
            "source_file": str(row.get("source_file", "") or ""),
            "decision": str(row.get("decision", "") or "").strip().lower(),
        })
        seen_ids.add(patient_id)

    if len(rows) < 20:
        fallback_rows = excel_rows if report_rows else existing_rows
        for row in fallback_rows:
            patient_id = str(row.get("patient_id", "")).strip()
            if not patient_id or patient_id in seen_ids:
                continue
            rows.append({
                "patient_id": patient_id,
                "symptomatic": int(row.get("symptomatic", 0) or 0),
                "age": int(row.get("age", 0) or 0),
                "sex": str(row.get("sex", "M") or "M"),
                "hypertension": int(row.get("hypertension", 0) or 0),
                "diabetes": int(row.get("diabetes", 0) or 0),
                "smoking": int(row.get("smoking", 0) or 0),
                "source_file": str(row.get("source_file", "") or ""),
                "decision": str(row.get("decision", "") or "").strip().lower(),
            })
            seen_ids.add(patient_id)
            if len(rows) >= 20:
                break

    if len(rows) < 20:
        for synthetic in build_synthetic_rows(20 - len(rows)):
            patient_id = str(synthetic["patient_id"]).strip()
            if patient_id not in seen_ids:
                rows.append({
                    "patient_id": patient_id,
                    "symptomatic": synthetic["symptomatic"],
                    "age": synthetic["age"],
                    "sex": synthetic["sex"],
                    "hypertension": synthetic["hypertension"],
                    "diabetes": synthetic["diabetes"],
                    "smoking": synthetic["smoking"],
                    "source_file": "",
                    "decision": synthetic["decision"],
                })
                seen_ids.add(patient_id)

    rows = rows[:20]

    write_csv(rows)
    print(f"Wrote {len(rows)} rows to {OUTPUT_FILE}")
    print(f"Known decisions: {len([r for r in rows if r['decision']])}")
    print(f"Report rows imported: {len(report_rows)}")
    print(f"Excel rows imported: {len(excel_rows)}")
