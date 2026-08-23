#!/usr/bin/env python3
"""DeepBridge AI - Clinical Decision Model Training Pipeline.

Trains Random Forest, XGBoost, and Gradient Boosting models, evaluates with 5-fold CV,
calibrates class probabilities, evaluates on test set, generates visual diagnostics
(Confusion Matrix, Feature Importance, SHAP Summary), exports to ONNX, validates ONNX inference,
and saves metadata JSON.
"""

from __future__ import annotations

import datetime
import json
import os
import sys
from pathlib import Path

import matplotlib
matplotlib.use("Agg")  # Non-interactive backend
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd

from sklearn.calibration import CalibratedClassifierCV
from sklearn.ensemble import GradientBoostingClassifier, RandomForestClassifier
from sklearn.metrics import (
    ConfusionMatrixDisplay,
    accuracy_score,
    classification_report,
    confusion_matrix,
    f1_score,
)
from sklearn.model_selection import StratifiedKFold, cross_val_score, train_test_split
from sklearn.utils.class_weight import compute_sample_weight
from xgboost import XGBClassifier

import shap
import onnxruntime as ort
from skl2onnx import convert_sklearn, update_registered_converter
from skl2onnx.common.data_types import FloatTensorType
from skl2onnx.common.shape_calculator import calculate_linear_classifier_output_shapes

try:
    import onnxmltools
    from onnxmltools.convert.xgboost.operator_converters.XGBoost import convert_xgboost
    update_registered_converter(
        XGBClassifier,
        "XGBClassifier",
        calculate_linear_classifier_output_shapes,
        convert_xgboost,
        options={"nocl": [True, False], "zipmap": [True, False, "columns"], "raw_scores": [True, False]},
    )
except Exception:
    pass

# Define sacred 22 feature names in exact order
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


def main() -> None:
    # Ensure output folder exists
    models_dir = Path("models")
    models_dir.mkdir(parents=True, exist_ok=True)

    # ----------------------------------------------------
    # STEP 1 — Load and split data
    # ----------------------------------------------------
    dataset_path = Path("data/training_dataset.csv")
    if not dataset_path.exists():
        raise FileNotFoundError(f"Training dataset not found at {dataset_path}")

    df = pd.read_csv(dataset_path)
    X_df = df[FEATURE_NAMES]
    y_series = df["decision_encoded"].astype(int)
    is_synthetic_series = df["is_synthetic"].astype(int)

    # Separate real and synthetic patients
    X_real = X_df[is_synthetic_series == 0]
    y_real = y_series[is_synthetic_series == 0]
    X_synth = X_df[is_synthetic_series == 1]
    y_synth = y_series[is_synthetic_series == 1]

    # All real patients to test set; synthetic 80/20 split
    X_synth_train, X_synth_test, y_synth_train, y_synth_test = train_test_split(
        X_synth, y_synth, test_size=0.20, random_state=42, stratify=y_synth
    )

    X_train_df = X_synth_train.copy()
    y_train = y_synth_train.values
    X_test_df = pd.concat([X_real, X_synth_test], ignore_index=True)
    y_test = pd.concat([y_real, y_synth_test], ignore_index=True).values

    X_train = X_train_df.values.astype(np.float32)
    X_test = X_test_df.values.astype(np.float32)

    print(f"[STEP 1] n_train: {len(X_train)}, n_test: {len(X_test)}")
    train_dist = dict(zip(*np.unique(y_train, return_counts=True)))
    test_dist = dict(zip(*np.unique(y_test, return_counts=True)))
    print(f"[STEP 1] Train class distribution: {train_dist}")
    print(f"[STEP 1] Test class distribution: {test_dist}")

    # ----------------------------------------------------
    # STEP 2 — Train 3 models, compare by 5-fold stratified CV F1-macro
    # ----------------------------------------------------
    skf = StratifiedKFold(n_splits=5, shuffle=True, random_state=42)

    # Model A: Random Forest
    model_a = RandomForestClassifier(
        n_estimators=200, max_depth=8, min_samples_leaf=2, class_weight="balanced", random_state=42
    )
    scores_a = cross_val_score(model_a, X_train, y_train, cv=skf, scoring="f1_macro")
    print(f"[STEP 2] Model A (Random Forest) CV F1-macro: {scores_a.mean():.4f} ± {scores_a.std():.4f}")

    # Model B: XGBoost
    sample_weights = compute_sample_weight("balanced", y_train)
    model_b = XGBClassifier(
        n_estimators=200, max_depth=5, learning_rate=0.05, eval_metric="mlogloss", random_state=42
    )
    scores_b = cross_val_score(model_b, X_train, y_train, cv=skf, scoring="f1_macro", params={"sample_weight": sample_weights})
    print(f"[STEP 2] Model B (XGBoost) CV F1-macro: {scores_b.mean():.4f} ± {scores_b.std():.4f}")

    # Model C: Gradient Boosting
    model_c = GradientBoostingClassifier(
        n_estimators=150, max_depth=4, learning_rate=0.08, random_state=42
    )
    scores_c = cross_val_score(model_c, X_train, y_train, cv=skf, scoring="f1_macro")
    print(f"[STEP 2] Model C (Gradient Boosting) CV F1-macro: {scores_c.mean():.4f} ± {scores_c.std():.4f}")

    candidates = [
        ("RandomForestClassifier", model_a, scores_a.mean(), None),
        ("XGBClassifier", model_b, scores_b.mean(), sample_weights),
        ("GradientBoostingClassifier", model_c, scores_c.mean(), None),
    ]
    candidates.sort(key=lambda item: item[2], reverse=True)
    best_name, best_unfitted_model, best_cv_f1, best_sample_weight = candidates[0]

    print(f"[STEP 2] Selected model: {best_name} with F1-macro = {best_cv_f1:.4f}")

    # ----------------------------------------------------
    # STEP 3 — Calibrate probabilities
    # ----------------------------------------------------
    calibrated_model = CalibratedClassifierCV(best_unfitted_model, method="isotonic", cv=3)
    if best_sample_weight is not None:
        calibrated_model.fit(X_train, y_train, sample_weight=best_sample_weight)
    else:
        calibrated_model.fit(X_train, y_train)
    print("[STEP 3] Calibration applied.")

    # ----------------------------------------------------
    # STEP 4 — Evaluate on test set
    # ----------------------------------------------------
    y_pred = calibrated_model.predict(X_test)
    target_names = ["Surveillance", "Medical", "Surgery"]
    report_str = classification_report(y_test, y_pred, target_names=target_names)
    overall_acc = accuracy_score(y_test, y_pred)
    overall_f1 = f1_score(y_test, y_pred, average="macro")

    print("[STEP 4] Test Set Classification Report:")
    print(report_str)
    print(f"[STEP 4] Overall Test Accuracy: {overall_acc:.4f}")
    print(f"[STEP 4] Overall Test Macro F1: {overall_f1:.4f}")

    # ----------------------------------------------------
    # STEP 5 — Confusion matrix
    # ----------------------------------------------------
    cm = confusion_matrix(y_test, y_pred)
    fig, ax = plt.subplots(figsize=(6, 5))
    disp = ConfusionMatrixDisplay(confusion_matrix=cm, display_labels=target_names)
    disp.plot(cmap="Blues", ax=ax, values_format="d")
    ax.set_title("DeepBridge AI — Clinical Prediction Confusion Matrix")
    plt.tight_layout()
    plt.savefig("models/confusion_matrix.png", dpi=150)
    plt.close()
    print("[STEP 5] Saved confusion matrix to models/confusion_matrix.png")

    # ----------------------------------------------------
    # STEP 6 — Feature importance
    # ----------------------------------------------------
    base_model = best_unfitted_model.__class__(**best_unfitted_model.get_params())
    if best_sample_weight is not None:
        base_model.fit(X_train, y_train, sample_weight=best_sample_weight)
    else:
        base_model.fit(X_train, y_train)

    importances = base_model.feature_importances_
    importance_df = pd.DataFrame({
        "feature": FEATURE_NAMES,
        "importance": importances
    }).sort_values("importance", ascending=True)

    top_15 = importance_df.tail(15)
    fig, ax = plt.subplots(figsize=(8, 6))
    ax.barh(top_15["feature"], top_15["importance"], color="#1f77b4")
    ax.set_xlabel("Importance")
    ax.set_title("DeepBridge AI — Feature Importance")
    plt.tight_layout()
    plt.savefig("models/feature_importance.png", dpi=150)
    plt.close()
    print("[STEP 6] Saved feature importance plot to models/feature_importance.png")

    # ----------------------------------------------------
    # STEP 7 — SHAP values
    # ----------------------------------------------------
    try:
        explainer = shap.TreeExplainer(base_model)
        shap_values = explainer.shap_values(X_test)
    except Exception as err:
        print(f"[STEP 7] TreeExplainer fallback triggered: {err}")
        explainer = shap.Explainer(base_model.predict_proba, X_train[:20])
        shap_obj = explainer(X_test[:30])
        shap_values = shap_obj.values if hasattr(shap_obj, "values") else shap_obj

    fig = plt.figure(figsize=(10, 6))
    shap.summary_plot(shap_values, X_test[:len(shap_values)] if isinstance(shap_values, np.ndarray) else X_test, plot_type="bar", show=False, max_display=10, feature_names=FEATURE_NAMES)
    plt.title("DeepBridge AI — SHAP Summary", fontsize=12)
    plt.tight_layout()
    plt.savefig("models/shap_summary.png", dpi=150)
    plt.close()

    if isinstance(shap_values, list):
        mean_abs_shap = np.mean([np.abs(sv).mean(axis=0) for sv in shap_values], axis=0)
    elif isinstance(shap_values, np.ndarray):
        if shap_values.ndim == 3:
            mean_abs_shap = np.abs(shap_values).mean(axis=(0, 2))
        else:
            mean_abs_shap = np.abs(shap_values).mean(axis=0)
    else:
        mean_abs_shap = np.abs(np.array(shap_values)).mean(axis=0)

    shap_df = pd.DataFrame({
        "feature_name": FEATURE_NAMES,
        "mean_abs_shap": mean_abs_shap
    }).sort_values("mean_abs_shap", ascending=False)

    shap_df.to_csv("models/shap_values.csv", index=False)
    print("[STEP 7] Saved SHAP summary to models/shap_summary.png and values to models/shap_values.csv")

    # ----------------------------------------------------
    # STEP 8 — ONNX export & Validation
    # ----------------------------------------------------
    initial_type = [("float_input", FloatTensorType([None, 22]))]
    target_opset = {"": 12, "ai.onnx.ml": 3}
    onnx_model = convert_sklearn(
        calibrated_model,
        initial_types=initial_type,
        target_opset=target_opset
    )
    onnx_path = "models/clinical_predictor.onnx"
    with open(onnx_path, "wb") as f:
        f.write(onnx_model.SerializeToString())
    print(f"[STEP 8] Exported ONNX model to {onnx_path}")

    # ONNX Validation
    try:
        sess = ort.InferenceSession(onnx_path)
        input_tensor_name = sess.get_inputs()[0].name
        output_tensor_names = [o.name for o in sess.get_outputs()]

        output_label_name = output_tensor_names[0]
        output_proba_name = output_tensor_names[1] if len(output_tensor_names) > 1 else output_tensor_names[0]

        sample_x = X_test[:3].astype(np.float32)
        sk_proba = calibrated_model.predict_proba(sample_x)

        ort_res = sess.run(output_tensor_names, {input_tensor_name: sample_x})
        raw_ort_proba = ort_res[1] if len(ort_res) > 1 else ort_res[0]

        if isinstance(raw_ort_proba, list) and isinstance(raw_ort_proba[0], dict):
            ort_proba = np.array([[row[c] for c in range(3)] for row in raw_ort_proba], dtype=np.float32)
        else:
            ort_proba = np.array(raw_ort_proba, dtype=np.float32)

        max_diff = float(np.max(np.abs(sk_proba - ort_proba)))
        if max_diff >= 0.05:
            raise AssertionError(f"ONNX probability divergence too high: max diff = {max_diff:.6f} >= 0.05")

        print("[STEP 8] ONNX validation PASSED")
        print(f"[STEP 8] Input tensor name: {input_tensor_name}")
        print(f"[STEP 8] Output tensor names: {output_tensor_names}")
    except Exception as e:
        print(f"[STEP 8] ONNX validation FAILED: {e}")
        raise

    # ----------------------------------------------------
    # STEP 9 — Save metadata JSON
    # ----------------------------------------------------
    top_5_features = importance_df.sort_values("importance", ascending=False)["feature"].head(5).tolist()
    n_real = int((is_synthetic_series == 0).sum())
    n_synthetic = int((is_synthetic_series == 1).sum())

    metadata = {
        "model_type": best_name,
        "best_cv_f1": round(float(best_cv_f1), 4),
        "test_accuracy": round(float(overall_acc), 4),
        "test_f1_macro": round(float(overall_f1), 4),
        "feature_names": FEATURE_NAMES,
        "feature_count": 22,
        "class_labels": {"0": "surveillance", "1": "medical", "2": "surgery"},
        "class_thresholds": {
            "surgery": "NASCET >= 70% OR (NASCET 50-69% AND symptomatic=1)",
            "medical": "NASCET >= 50% AND symptomatic=0",
            "surveillance": "NASCET < 50%"
        },
        "training_date": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "n_real_patients": n_real,
        "n_synthetic_patients": n_synthetic,
        "input_tensor_name": input_tensor_name,
        "output_label_tensor_name": output_label_name,
        "output_proba_tensor_name": output_proba_name,
        "top_5_features": top_5_features,
        "disclaimer": "This prediction is a decision support tool only. Clinical judgment of a qualified physician is required before any treatment decision."
    }

    metadata_path = "models/clinical_predictor_metadata.json"
    with open(metadata_path, "w", encoding="utf-8") as f:
        json.dump(metadata, f, indent=2)
    print(f"[STEP 9] Saved metadata to {metadata_path}")


if __name__ == "__main__":
    main()
