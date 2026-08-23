#!/usr/bin/env python3
"""Shared feature extraction logic for carotid clinical risk modeling.

Features order (exact):
1. nascet_left_common
2. nascet_right_common
3. nascet_left_internal
4. nascet_right_internal
5. nascet_max
6. nascet_mean
7. nascet_asymmetry
8. calc_vol_left_mm3
9. calc_vol_right_mm3
10. calc_vol_total_mm3
11. calc_vol_asymmetry
12. calc_density_mean_hu
13. calc_density_max_hu
14. grade_max_encoded
15. bilateral_severe
16. symptomatic
17. age
18. sex_encoded
19. hypertension
20. diabetes
21. smoking
22. risk_score
"""

from __future__ import annotations

import math
from typing import Any, Iterable

import numpy as np

FEATURE_NAMES = [
    "nascet_left_common",
    "nascet_right_common",
    "nascet_left_internal",
    "nascet_right_internal",
    "nascet_max",
    "nascet_mean",
    "nascet_asymmetry",
    "calc_vol_left_mm3",
    "calc_vol_right_mm3",
    "calc_vol_total_mm3",
    "calc_vol_asymmetry",
    "calc_density_mean_hu",
    "calc_density_max_hu",
    "grade_max_encoded",
    "bilateral_severe",
    "symptomatic",
    "age",
    "sex_encoded",
    "hypertension",
    "diabetes",
    "smoking",
    "risk_score",
]

GRADE_TO_INT = {
    "normal": 0,
    "mild": 1,
    "moderate": 2,
    "severe": 3,
    "occlusion": 4,
}


def _warn_missing(name: str) -> None:
    print(f"Warning: Missing value for {name}; using 0.0")


def _to_float(value: Any, field_name: str, default: float = 0.0) -> float:
    if value is None or value == "":
        _warn_missing(field_name)
        return float(default)
    try:
        return float(value)
    except (TypeError, ValueError):
        _warn_missing(field_name)
        return float(default)


def _to_int(value: Any, field_name: str, default: int = 0) -> int:
    if value is None or value == "":
        _warn_missing(field_name)
        return int(default)
    if isinstance(value, bool):
        return int(value)
    if isinstance(value, (int, float)):
        return int(value)
    if isinstance(value, str):
        text = value.strip().lower()
        if text in {"true", "yes", "y", "1"}:
            return 1
        if text in {"false", "no", "n", "0"}:
            return 0
        try:
            return int(float(text))
        except ValueError:
            pass
    _warn_missing(field_name)
    return int(default)


def _safe_mean(values: Iterable[float]) -> float:
    list_values = [float(v) for v in values if v is not None]
    if not list_values:
        return 0.0
    return float(sum(list_values) / len(list_values))


def _extract_candidates(json_report: dict) -> list[dict]:
    candidates: list[dict] = []
    if not isinstance(json_report, dict):
        return candidates

    for key in [
        "Carotids",
        "carotids",
        "CarotidFindings",
        "carotid_findings",
        "StenosisFindings",
        "stenosis_findings",
        "Findings",
        "findings",
        "Segments",
        "segments",
    ]:
        value = json_report.get(key)
        if isinstance(value, list):
            for item in value:
                if isinstance(item, dict):
                    candidates.append(item)

    if not candidates and isinstance(json_report.get("data"), list):
        for item in json_report["data"]:
            if isinstance(item, dict):
                candidates.append(item)

    return candidates


def _record_text(record: dict) -> str:
    side = str(record.get("Side") or record.get("side") or record.get("Laterality") or record.get("laterality") or "")
    segment = str(record.get("Segment") or record.get("segment") or record.get("Type") or record.get("type") or record.get("Name") or record.get("name") or "")
    label = str(record.get("Label") or record.get("label") or record.get("CarotidLabel") or record.get("carotid_label") or "")
    return f"{side} {segment} {label}".lower()


def _find_record_by_keywords(json_report: dict, side_keywords: list[str], segment_keywords: list[str]) -> dict:
    candidates = _extract_candidates(json_report)
    for item in candidates:
        text = _record_text(item)
        if all(keyword in text for keyword in side_keywords) and all(keyword in text for keyword in segment_keywords):
            return item
    for item in candidates:
        text = _record_text(item)
        if all(keyword in text for keyword in side_keywords):
            return item
    return {}


def _find_record_by_label(json_report: dict, label: int) -> dict:
    for item in _extract_candidates(json_report):
        value = item.get("Label")
        if value is None:
            value = item.get("label")
        if value is None:
            value = item.get("CarotidLabel")
        if value is None:
            value = item.get("carotid_label")
        if value is not None and str(value) == str(label):
            return item

    items = _extract_candidates(json_report)
    if len(items) >= label and isinstance(items[label - 1], dict):
        return items[label - 1]
    return {}


def _extract_grade_value(record: dict) -> int:
    if not record:
        return 0
    grade = (
        record.get("Grade")
        or record.get("grade")
        or record.get("ClinicalGrade")
        or record.get("clinical_grade")
        or record.get("Severity")
        or record.get("severity")
        or 0
    )

    if isinstance(grade, str):
        grade_name = grade.strip().lower()
        return GRADE_TO_INT.get(grade_name, 0)
    if isinstance(grade, (int, float)):
        return int(grade)
    return 0


def _extract_nascet(record: dict) -> float:
    if not record:
        return 0.0

    for key in [
        "NASCETPercent",
        "NASCET",
        "nascet_percent",
        "StenosisPercent",
        "stenosis_percent",
        "PercentStenosis",
        "percent_stenosis",
    ]:
        if key in record and record[key] is not None:
            return _to_float(record[key], key, 0.0)

    min_diam = _to_float(
        record.get("MinimumDiameterMm")
        or record.get("minimum_diameter_mm")
        or record.get("DminMm")
        or record.get("dmin_mm")
        or record.get("MinimumDiameter")
        or record.get("minimum_diameter")
        or 0.0,
        "MinimumDiameterMm",
        0.0,
    )
    ref_diam = _to_float(
        record.get("ReferenceDiameterMm")
        or record.get("reference_diameter_mm")
        or record.get("DrefMm")
        or record.get("dref_mm")
        or record.get("ReferenceDiameter")
        or record.get("reference_diameter")
        or 0.0,
        "ReferenceDiameterMm",
        0.0,
    )

    if ref_diam > 0:
        return max(0.0, (1.0 - min_diam / ref_diam) * 100.0)
    return 0.0


def _extract_volume_mm3(record: dict) -> float:
    if not record:
        return 0.0

    for key in [
        "CalcifiedVolumeMm3",
        "calcified_volume_mm3",
        "TotalPlaqueVolumeMm3",
        "total_plaque_volume_mm3",
        "VolumeMm3",
        "volume_mm3",
        "VolumeMm",
        "volume_mm",
        "CalcVolMm3",
        "calc_vol_mm3",
        "VesselVolumeMm3",
        "vessel_volume_mm3",
        "Volume",
        "volume",
    ]:
        if key in record and record[key] is not None:
            return _to_float(record[key], key, 0.0)
    return 0.0


def _extract_density(record: dict, density_kind: str) -> float:
    if not record:
        return 0.0
    if density_kind == "mean":
        keys = [
            "MeanPlaqueHu",
            "mean_plaque_hu",
            "DensityMeanHu",
            "density_mean_hu",
            "MeanDensityHu",
            "mean_density_hu",
            "MeanHU",
            "mean_hu",
            "CalcDensityMeanHu",
            "calc_density_mean_hu",
        ]
    else:
        keys = [
            "MaxPlaqueHu",
            "max_plaque_hu",
            "DensityMaxHu",
            "density_max_hu",
            "MaxDensityHu",
            "max_density_hu",
            "MaxHU",
            "max_hu",
            "CalcDensityMaxHu",
            "calc_density_max_hu",
        ]

    for key in keys:
        if key in record and record[key] is not None:
            return _to_float(record[key], key, 0.0)
    return 0.0


def _extract_clinical_value(clinical_row: dict, *keys: str, default: Any = 0) -> Any:
    if not isinstance(clinical_row, dict):
        return default

    for key in keys:
        if key in clinical_row and clinical_row[key] is not None:
            return clinical_row[key]
    for key in [k.lower() for k in keys]:
        if key in {k.lower() for k in clinical_row.keys()}:
            for found_key, value in clinical_row.items():
                if found_key.lower() == key:
                    return value
    return default


def _get_sex_encoded(clinical_row: dict) -> int:
    sex_value = _extract_clinical_value(clinical_row, "sex", "Sex", "patient_sex", "PatientSex", default="")
    if isinstance(sex_value, str):
        text = sex_value.strip().lower()
        if text in {"f", "female", "woman"}:
            return 0
        if text in {"m", "male", "man"}:
            return 1
    return _to_int(sex_value, "sex_encoded", 0)


def compute_risk_score(features: dict) -> float:
    """Compute the clinical risk score from the same formula used by the project."""
    score = (
        _to_float(features.get("nascet_max"), "nascet_max", 0.0) * 0.4
        + _to_float(features.get("symptomatic"), "symptomatic", 0.0) * 30.0
        + _to_float(features.get("calc_vol_total_mm3"), "calc_vol_total_mm3", 0.0) * 0.01
        + _to_float(features.get("age"), "age", 0.0) * 0.2
        + _to_float(features.get("hypertension"), "hypertension", 0.0) * 5.0
        + _to_float(features.get("diabetes"), "diabetes", 0.0) * 3.0
        + _to_float(features.get("smoking"), "smoking", 0.0) * 2.0
    )
    return float(score)


def extract_features(json_report: dict, clinical_row: dict) -> dict:
    """Build the complete 22-feature dictionary used by the clinical model."""

    left_common_record = _find_record_by_keywords(json_report, ["left"], ["common", "proximal"])
    right_common_record = _find_record_by_keywords(json_report, ["right"], ["common", "proximal"])
    left_internal_record = _find_record_by_keywords(json_report, ["left"], ["internal", "distal"])
    right_internal_record = _find_record_by_keywords(json_report, ["right"], ["internal", "distal"])

    if not left_common_record:
        left_common_record = _find_record_by_label(json_report, 1)
    if not right_common_record:
        right_common_record = _find_record_by_label(json_report, 2)
    if not left_internal_record:
        left_internal_record = _find_record_by_label(json_report, 3)
    if not right_internal_record:
        right_internal_record = _find_record_by_label(json_report, 4)

    nascet_left_common = _extract_nascet(left_common_record)
    nascet_right_common = _extract_nascet(right_common_record)
    nascet_left_internal = _extract_nascet(left_internal_record)
    nascet_right_internal = _extract_nascet(right_internal_record)

    values = [nascet_left_common, nascet_right_common, nascet_left_internal, nascet_right_internal]
    nascet_max = max(values) if values else 0.0
    nascet_mean = _safe_mean(values)
    left_max = max(nascet_left_common, nascet_left_internal)
    right_max = max(nascet_right_common, nascet_right_internal)
    nascet_asymmetry = abs(left_max - right_max)

    calc_vol_left = _extract_volume_mm3(left_common_record) + _extract_volume_mm3(left_internal_record)
    calc_vol_right = _extract_volume_mm3(right_common_record) + _extract_volume_mm3(right_internal_record)
    calc_vol_total = calc_vol_left + calc_vol_right
    calc_vol_asymmetry = (abs(calc_vol_left - calc_vol_right) / calc_vol_total * 100.0) if calc_vol_total > 0 else 0.0

    calc_density_mean = _safe_mean([
        _extract_density(left_common_record, "mean"),
        _extract_density(right_common_record, "mean"),
        _extract_density(left_internal_record, "mean"),
        _extract_density(right_internal_record, "mean"),
    ])
    calc_density_max = max([
        _extract_density(left_common_record, "max"),
        _extract_density(right_common_record, "max"),
        _extract_density(left_internal_record, "max"),
        _extract_density(right_internal_record, "max"),
    ]) if any([
        _extract_density(left_common_record, "max"),
        _extract_density(right_common_record, "max"),
        _extract_density(left_internal_record, "max"),
        _extract_density(right_internal_record, "max"),
    ]) else 0.0

    grades = [
        _extract_grade_value(left_common_record),
        _extract_grade_value(right_common_record),
        _extract_grade_value(left_internal_record),
        _extract_grade_value(right_internal_record),
    ]
    grade_max_encoded = max(grades) if grades else 0
    left_internal_grade = _extract_grade_value(left_internal_record)
    right_internal_grade = _extract_grade_value(right_internal_record)
    bilateral_severe = 1 if left_internal_grade >= GRADE_TO_INT["severe"] and right_internal_grade >= GRADE_TO_INT["severe"] else 0

    symptomatic = _to_int(
        _extract_clinical_value(clinical_row, "symptomatic", "Symptomatic", default=0),
        "symptomatic",
        0,
    )
    age = _to_float(_extract_clinical_value(clinical_row, "age", "Age", "patient_age", "PatientAge", default=0), "age", 0.0)
    sex_encoded = _get_sex_encoded(clinical_row)
    hypertension = _to_int(_extract_clinical_value(clinical_row, "hypertension", "Hypertension", default=0), "hypertension", 0)
    diabetes = _to_int(_extract_clinical_value(clinical_row, "diabetes", "Diabetes", default=0), "diabetes", 0)
    smoking = _to_int(_extract_clinical_value(clinical_row, "smoking", "Smoking", default=0), "smoking", 0)

    features = {
        "nascet_left_common": float(nascet_left_common),
        "nascet_right_common": float(nascet_right_common),
        "nascet_left_internal": float(nascet_left_internal),
        "nascet_right_internal": float(nascet_right_internal),
        "nascet_max": float(nascet_max),
        "nascet_mean": float(nascet_mean),
        "nascet_asymmetry": float(nascet_asymmetry),
        "calc_vol_left_mm3": float(calc_vol_left),
        "calc_vol_right_mm3": float(calc_vol_right),
        "calc_vol_total_mm3": float(calc_vol_total),
        "calc_vol_asymmetry": float(calc_vol_asymmetry),
        "calc_density_mean_hu": float(calc_density_mean),
        "calc_density_max_hu": float(calc_density_max),
        "grade_max_encoded": float(grade_max_encoded),
        "bilateral_severe": float(bilateral_severe),
        "symptomatic": float(symptomatic),
        "age": float(age),
        "sex_encoded": float(sex_encoded),
        "hypertension": float(hypertension),
        "diabetes": float(diabetes),
        "smoking": float(smoking),
    }
    features["risk_score"] = compute_risk_score(features)
    return features


def features_to_array(features: dict, feature_names: list[str]) -> np.ndarray:
    if not feature_names:
        raise ValueError("feature_names must not be empty")
    values = []
    for name in feature_names:
        value = features.get(name, 0.0)
        values.append(float(value))
    return np.asarray(values, dtype=np.float32)


if __name__ == "__main__":
    sample_report = {
        "StenosisFindings": [
            {"Label": 1, "Side": "Left", "Segment": "Common", "StenosisPercent": 40.0, "Grade": "Moderate", "VolumeMm3": 120.0, "DensityMeanHu": 55.0, "DensityMaxHu": 160.0},
            {"Label": 2, "Side": "Right", "Segment": "Common", "StenosisPercent": 60.0, "Grade": "Severe", "VolumeMm3": 150.0, "DensityMeanHu": 65.0, "DensityMaxHu": 170.0},
            {"Label": 3, "Side": "Left", "Segment": "Internal", "StenosisPercent": 70.0, "Grade": "Severe", "VolumeMm3": 200.0, "DensityMeanHu": 58.0, "DensityMaxHu": 155.0},
            {"Label": 4, "Side": "Right", "Segment": "Internal", "StenosisPercent": 80.0, "Grade": "Severe", "VolumeMm3": 210.0, "DensityMeanHu": 62.0, "DensityMaxHu": 180.0},
        ]
    }
    sample_clinical = {"symptomatic": 1, "age": 66, "sex": "F", "hypertension": 1, "diabetes": 0, "smoking": 1}

    features = extract_features(sample_report, sample_clinical)
    arr = features_to_array(features, FEATURE_NAMES)
    print(features)
    print(arr.shape)
    print(arr.dtype)
