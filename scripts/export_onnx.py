"""
export_onnx.py
DeepBridge AI — Export a trained nnU-Net model to ONNX format.

Usage:
    python export_onnx.py <checkpoint_path> <output_onnx_path>

Arguments:
    checkpoint_path   — Path to the trained nnU-Net checkpoint directory
                        (the folder containing checkpoint_best.pth or
                        checkpoint_final.pth, plans.json, dataset.json).
    output_onnx_path  — Path where the .onnx file will be saved.
                        Example: ./models/deepbridge_carotids.onnx

Requirements:
    pip install torch onnx onnxruntime nnunetv2

Notes:
    - Run this script AFTER nnU-Net training is complete on cloud GPU.
    - The script prints the input/output tensor names and input shape.
      Person A needs these to configure InferenceEngine.cs constants:
          INPUT_TENSOR_NAME, OUTPUT_TENSOR_NAME, and the [1,1,Z,Y,X] dims.
"""

import sys
import os
import argparse

# ── Dependency checks ─────────────────────────────────────────────────────────

REQUIRED_PACKAGES = ["torch", "onnx", "onnxruntime", "nnunetv2"]

for pkg in REQUIRED_PACKAGES:
    try:
        __import__(pkg)
    except ImportError:
        print(f"[FATAL] Required package not installed: {pkg}")
        print(f"  Run: pip install {pkg}")
        sys.exit(1)

import torch
import onnx
import onnxruntime as ort
import numpy as np

# ─────────────────────────────────────────────────────────────────────────────
# Constants — must match the nnU-Net training configuration
# ─────────────────────────────────────────────────────────────────────────────

# TODO: Confirm with Person D once training is complete.
#       These are the expected output classes (0=background, 1-4=carotid segments).
NUM_CLASSES = 5

# Dummy input spatial dimensions used for ONNX shape validation.
# Using small dims to avoid memory issues during export validation.
# The final model will accept dynamic spatial sizes.
DUMMY_Z = 64
DUMMY_Y = 128
DUMMY_X = 128

# ONNX opset version — 17 is widely supported by OnnxRuntime 1.19+
ONNX_OPSET = 17


# ─────────────────────────────────────────────────────────────────────────────
# Model loading
# ─────────────────────────────────────────────────────────────────────────────

def load_nnunet_model(checkpoint_path: str) -> torch.nn.Module:
    """
    Load a trained nnU-Net v2 model from a checkpoint directory.

    Expects one of these files to be present in checkpoint_path:
        - checkpoint_final.pth  (preferred — fully trained)
        - checkpoint_best.pth   (fallback — best validation checkpoint)

    Returns a PyTorch nn.Module in eval() mode on CPU.
    """
    # Locate checkpoint file
    for fname in ("checkpoint_final.pth", "checkpoint_best.pth"):
        ckpt_file = os.path.join(checkpoint_path, fname)
        if os.path.isfile(ckpt_file):
            print(f"[INFO] Loading checkpoint: {ckpt_file}")
            break
    else:
        raise FileNotFoundError(
            f"No checkpoint found in {checkpoint_path}.\n"
            f"Expected: checkpoint_final.pth or checkpoint_best.pth"
        )

    # nnU-Net v2 model loading via its own API
    try:
        from nnunetv2.inference.predict_from_raw_data import nnUNetPredictor
        from nnunetv2.utilities.file_path_utilities import get_output_folder
    except ImportError:
        raise ImportError(
            "nnunetv2 is installed but the required submodules are not found. "
            "Ensure you have nnU-Net v2 (pip install nnunetv2)."
        )

    # Build the predictor — this loads plans, dataset config, and weights
    predictor = nnUNetPredictor(
        tile_step_size=0.5,
        use_gaussian=True,
        use_mirroring=False,   # Disable test-time augmentation for ONNX export
        perform_everything_on_device=False,
        device=torch.device("cpu"),
        verbose=False,
    )

    predictor.initialize_from_trained_model_folder(
        model_training_output_dir=checkpoint_path,
        use_folds=(0,),           # TODO: use all folds if ensemble was trained
        checkpoint_name="checkpoint_final",
    )

    network = predictor.network
    network.eval()
    print(f"[INFO] Model architecture: {network.__class__.__name__}")
    return network


# ─────────────────────────────────────────────────────────────────────────────
# ONNX export
# ─────────────────────────────────────────────────────────────────────────────

def export_to_onnx(model: torch.nn.Module, output_path: str) -> str:
    """
    Export a PyTorch model to ONNX with dynamic spatial axes.

    Returns the path to the exported .onnx file.
    """
    # Dummy input: [batch=1, channels=1, Z, Y, X]
    # TODO: Adjust channels if the model was trained on multi-modality data.
    dummy_input = torch.zeros(1, 1, DUMMY_Z, DUMMY_Y, DUMMY_X, dtype=torch.float32)

    print(f"[INFO] Exporting with dummy input shape: {list(dummy_input.shape)}")

    # Dynamic axes allow the model to accept any spatial size at inference time
    dynamic_axes = {
        "input":  {0: "batch", 2: "Z", 3: "Y", 4: "X"},
        "output": {0: "batch", 2: "Z", 3: "Y", 4: "X"},
    }

    os.makedirs(os.path.dirname(os.path.abspath(output_path)), exist_ok=True)

    with torch.no_grad():
        torch.onnx.export(
            model,
            dummy_input,
            output_path,
            export_params=True,
            opset_version=ONNX_OPSET,
            do_constant_folding=True,
            input_names=["input"],
            output_names=["output"],
            dynamic_axes=dynamic_axes,
            verbose=False,
        )

    print(f"[INFO] ONNX model saved to: {output_path}")
    return output_path


# ─────────────────────────────────────────────────────────────────────────────
# ONNX validation
# ─────────────────────────────────────────────────────────────────────────────

def validate_onnx(output_path: str) -> None:
    """
    Validate the exported ONNX model by:
      1. Running onnx.checker to verify structural integrity.
      2. Running a dummy inference with OnnxRuntime and checking output shape.
      3. Printing tensor names and shapes for Person A (InferenceEngine.cs config).
    """
    print("\n[VALIDATION] Checking ONNX model structure ...")

    # ── Structural check ──────────────────────────────────────────────────
    model_proto = onnx.load(output_path)
    onnx.checker.check_model(model_proto)
    print("  OK Model structure is valid (onnx.checker passed).")

    # ── Extract and print tensor metadata ────────────────────────────────
    graph = model_proto.graph

    print("\n  === Tensor information for InferenceEngine.cs configuration ===")
    print(f"  INPUT_TENSOR_NAME  = \"{graph.input[0].name}\"")
    print(f"  OUTPUT_TENSOR_NAME = \"{graph.output[0].name}\"")

    input_shape = [
        d.dim_value if d.dim_value > 0 else f"<dynamic:{d.dim_param}>"
        for d in graph.input[0].type.tensor_type.shape.dim
    ]
    output_shape = [
        d.dim_value if d.dim_value > 0 else f"<dynamic:{d.dim_param}>"
        for d in graph.output[0].type.tensor_type.shape.dim
    ]
    print(f"  Input shape        = {input_shape}")
    print(f"  Output shape       = {output_shape}")
    print("  ================================================================\n")

    # ── Runtime inference test ────────────────────────────────────────────
    print("[VALIDATION] Running dummy inference with OnnxRuntime ...")

    sess = ort.InferenceSession(output_path, providers=["CPUExecutionProvider"])
    input_name  = sess.get_inputs()[0].name
    output_name = sess.get_outputs()[0].name

    dummy_np = np.zeros(
        (1, 1, DUMMY_Z, DUMMY_Y, DUMMY_X), dtype=np.float32
    )

    outputs = sess.run([output_name], {input_name: dummy_np})
    out = outputs[0]

    print(f"  Inference OK — raw output shape: {list(out.shape)}")

    # Expected: [1, NUM_CLASSES, Z, Y, X]
    expected_shape = (1, NUM_CLASSES, DUMMY_Z, DUMMY_Y, DUMMY_X)
    if out.shape == expected_shape:
        print(f"  Output shape matches expected {expected_shape} — PASS.")
    else:
        print(
            f"  [WARNING] Output shape {out.shape} does not match "
            f"expected {expected_shape}.\n"
            f"  Review NUM_CLASSES constant (currently {NUM_CLASSES}) "
            f"and update InferenceEngine.cs accordingly."
        )


# ─────────────────────────────────────────────────────────────────────────────
# Entry point
# ─────────────────────────────────────────────────────────────────────────────

def main() -> None:
    parser = argparse.ArgumentParser(
        description="Export a trained nnU-Net model to ONNX for DeepBridge AI."
    )
    parser.add_argument(
        "checkpoint_path",
        help=(
            "Path to the nnU-Net training output folder "
            "(contains checkpoint_final.pth / checkpoint_best.pth)."
        ),
    )
    parser.add_argument(
        "output_onnx_path",
        help="Destination path for the exported .onnx file.",
    )
    args = parser.parse_args()

    print("=" * 70)
    print("  DeepBridge AI — nnU-Net ONNX Exporter")
    print("=" * 70)
    print(f"  Checkpoint : {os.path.abspath(args.checkpoint_path)}")
    print(f"  Output     : {os.path.abspath(args.output_onnx_path)}")
    print("=" * 70 + "\n")

    # 1. Load the trained model
    model = load_nnunet_model(args.checkpoint_path)

    # 2. Export to ONNX
    export_to_onnx(model, args.output_onnx_path)

    # 3. Validate the exported model
    validate_onnx(args.output_onnx_path)

    print("\n[DONE] ONNX export and validation complete.")
    print("       Copy the tensor names above into InferenceEngine.cs:")
    print("         INPUT_TENSOR_NAME  = ...")
    print("         OUTPUT_TENSOR_NAME = ...")


if __name__ == "__main__":
    main()
