"""
FastAPI backend for the carotid labeler.
Run:  uvicorn app:app --reload --port 8000
Then open http://localhost:8000
"""

import base64
import csv
import io
import json
import os
import numpy as np
from fastapi import FastAPI, Body
from fastapi.responses import Response, FileResponse, JSONResponse
from fastapi.staticfiles import StaticFiles
from PIL import Image

from engine import Study, LABELS
import db

app = FastAPI(title="Carotid Labeler")
db.init_db()

STATE = {"study": None, "undo_stack": [], "project_id": None}
MAX_UNDO = 20


def _voxel_counts(st):
    return {LABELS[k]: int((st.mask == k).sum()) for k in LABELS}


def _series_uid(st):
    try:
        return st.vol.GetMetaData("0020|000e")
    except Exception:
        return ""


def _study_meta(st):
    stats = st.stats()
    return {
        "patient_id": os.path.basename(st.dicom_dir.rstrip("/\\")) or "patient",
        "series_uid": _series_uid(st),
        "nz": st.nz, "ny": st.ny, "nx": st.nx,
        "spacing": list(st.vol.GetSpacing()),
        "dcm_count": len(getattr(st, "dcm_files", []) or []),
        "window_center": stats["window"]["center"],
        "window_width": stats["window"]["width"],
    }


def _load_study_from_folder(folder):
    """Load a DICOM folder into STATE, register it in the DB, and restore any
    saved mask. Returns (result_dict, error_or_None)."""
    if not os.path.isdir(folder):
        return None, f"not a folder: {folder}"
    try:
        st = Study(folder)
    except Exception as e:
        return None, f"{e} (path: {folder})"
    STATE["study"] = st
    STATE["undo_stack"] = []
    pid = db.upsert_project(st.dicom_dir, _study_meta(st))
    STATE["project_id"] = pid
    # DB is the source of truth for annotations across sessions
    saved = db.load_annotation(pid, st.arr.shape)
    if saved is not None:
        st.mask = saved
        st.restored_voxels = int((saved > 0).sum())
    db.log(pid, "open", _voxel_counts(st))
    result = st.stats()
    result["project_id"] = pid
    files = getattr(st, "dcm_files", [])
    if files:
        result["sample_dcm"] = files[len(files) // 2]
    return result, None


def _db_save(action="save"):
    st = STATE["study"]
    pid = STATE.get("project_id")
    if st is None or pid is None:
        return None
    counts = _voxel_counts(st)
    db.save_annotation(pid, st.mask, counts, action=action)
    return counts


def _push_undo(st):
    STATE["undo_stack"].append(st.snapshot())
    if len(STATE["undo_stack"]) > MAX_UNDO:
        STATE["undo_stack"].pop(0)

# ----- color per label, RGBA, for the overlay PNG ------------------------
COLORS = {
    1: (255, 80, 80),     # CCG  — Carotide commune gauche
    2: (80, 160, 255),    # CCD  — Carotide commune droite
    3: (255, 200, 60),    # CIG  — Carotide interne gauche
    4: (120, 255, 120),   # CID  — Carotide interne droite
}


@app.post("/api/load")
def load(payload: dict = Body(...)):
    folder = payload["folder"]
    print(f"[LOAD] folder: {repr(folder)}", flush=True)
    result, err = _load_study_from_folder(folder)
    if err:
        return JSONResponse({"error": err}, status_code=400)
    return result


@app.get("/api/projects")
def projects():
    """List every saved project (for the landing-screen browser)."""
    return {"projects": db.list_projects()}


@app.post("/api/project/open")
def project_open(payload: dict = Body(...)):
    """Reopen a saved project by id (reloads its DICOM series + stored mask)."""
    row = db.get_project(payload.get("id"))
    if not row:
        return JSONResponse({"error": "project not found"}, status_code=404)
    result, err = _load_study_from_folder(row["dicom_dir"])
    if err:
        return JSONResponse({"error": err, "dicom_dir": row["dicom_dir"]}, status_code=400)
    return result


@app.post("/api/project/delete")
def project_delete(payload: dict = Body(...)):
    """Forget a saved project. DICOM files on disk are never touched."""
    pid = payload.get("id")
    db.delete_project(pid)
    if STATE.get("project_id") == pid:
        STATE["project_id"] = None
    return {"ok": True}


@app.post("/api/save_db")
def save_db(payload: dict = Body(...)):
    """Persist the current mask to the local database (called on edits / autosave)."""
    counts = _db_save(payload.get("action", "save"))
    if counts is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    return {"ok": True, "labeled_voxels": counts}


@app.get("/api/db/health")
def db_health():
    """Database status, structure and counts for the landing-page panel."""
    return db.health()


@app.get("/api/db/sample")
def db_sample(table: str = "projects", limit: int = 8):
    """A few sample rows of a table so the user can inspect stored data."""
    return db.sample(table, limit)


@app.get("/api/preview")
def preview(folder: str):
    print(f"[PREVIEW] folder: {repr(folder)}", flush=True)
    if not os.path.isdir(folder):
        print(f"[PREVIEW] not a directory", flush=True)
        return JSONResponse({"error": f"not a folder: {folder}"}, status_code=400)
    files = []
    for root, _, fnames in os.walk(folder):
        for f in fnames:
            ext = os.path.splitext(f)[1].lower()
            if ext in (".dcm", "") or ext.startswith("."):
                files.append(f)
    dcm = [f for f in files if f.lower().endswith(".dcm")]
    other = [f for f in files if not f.lower().endswith(".dcm")]
    print(f"[PREVIEW] dcm_count={len(dcm)} other={len(other)}", flush=True)
    return {
        "folder": folder,
        "dcm_count": len(dcm),
        "other_count": len(other),
        "samples": (dcm or other)[:8],
    }


@app.get("/api/browse")
async def browse():
    import asyncio, subprocess
    print("[BROWSE] dialog requested", flush=True)
    def _dialog():
        try:
            cmd = (
                "Add-Type -AssemblyName System.Windows.Forms; "
                "[System.Windows.Forms.Application]::EnableVisualStyles(); "
                "$owner = New-Object System.Windows.Forms.Form; "
                "$owner.TopMost = $true; $owner.Opacity = 0; $owner.Show(); "
                "$d = New-Object System.Windows.Forms.FolderBrowserDialog; "
                "$d.Description = 'Select patient DICOM folder'; "
                "$d.ShowNewFolderButton = $false; "
                "if ($d.ShowDialog($owner) -eq 'OK') { $d.SelectedPath } else { '' }"
            )
            r = subprocess.run(
                ["powershell", "-NoProfile", "-NonInteractive", "-Command", cmd],
                capture_output=True, text=True, timeout=300
            )
            folder = r.stdout.strip()
            print(f"[BROWSE] powershell stdout: {repr(folder)}", flush=True)
            print(f"[BROWSE] powershell stderr: {repr(r.stderr.strip())}", flush=True)
            return folder
        except Exception as e:
            print(f"[BROWSE] exception: {e}", flush=True)
            return ""
    folder = await asyncio.get_event_loop().run_in_executor(None, _dialog)
    print(f"[BROWSE] returning folder: {repr(folder)}", flush=True)
    return {"folder": folder}


@app.get("/api/sagittal/{x}")
def sagittal_img(x: int, center: int = 200, width: int = 600):
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study loaded"}, status_code=400)
    x = int(np.clip(x, 0, st.nx - 1))
    lo, hi = center - width / 2, center + width / 2
    g = (np.flipud(np.clip((st.arr[:, :, x] - lo) / (hi - lo), 0, 1)) * 255).astype(np.uint8)
    buf = io.BytesIO()
    Image.fromarray(np.stack([g, g, g], axis=-1)).save(buf, format="PNG")
    return Response(buf.getvalue(), media_type="image/png")


@app.get("/api/coronal/{y}")
def coronal_img(y: int, center: int = 200, width: int = 600):
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study loaded"}, status_code=400)
    y = int(np.clip(y, 0, st.ny - 1))
    lo, hi = center - width / 2, center + width / 2
    g = (np.flipud(np.clip((st.arr[:, y, :] - lo) / (hi - lo), 0, 1)) * 255).astype(np.uint8)
    buf = io.BytesIO()
    Image.fromarray(np.stack([g, g, g], axis=-1)).save(buf, format="PNG")
    return Response(buf.getvalue(), media_type="image/png")


@app.get("/api/slice/{z}")
def slice_img(z: int, center: int = 200, width: int = 600):
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study loaded"}, status_code=400)
    g = st.window_slice(z, center, width)
    rgb = np.stack([g, g, g], axis=-1)
    buf = io.BytesIO()
    Image.fromarray(rgb).save(buf, format="PNG")
    return Response(buf.getvalue(), media_type="image/png")


@app.get("/api/mask/{z}")
def mask_img(z: int):
    st = STATE["study"]
    m = st.mask_slice(z)
    rgba = np.zeros((*m.shape, 4), dtype=np.uint8)
    for lab, col in COLORS.items():
        sel = m == lab
        rgba[sel, 0], rgba[sel, 1], rgba[sel, 2] = col
        rgba[sel, 3] = 160
    buf = io.BytesIO()
    Image.fromarray(rgba).save(buf, format="PNG")
    return Response(buf.getvalue(), media_type="image/png")


@app.post("/api/push_undo")
def push_undo_ep():
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    _push_undo(st)
    return {"ok": True}


@app.post("/api/undo")
def undo():
    if not STATE["undo_stack"]:
        return JSONResponse({"error": "nothing to undo"}, status_code=400)
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    snap = STATE["undo_stack"].pop()
    st.restore(snap)
    st.save_mask()
    return st.stats()


@app.post("/api/paint")
def paint(payload: dict = Body(...)):
    st = STATE["study"]
    st.paint(
        payload["z"], payload["x"], payload["y"], payload["label"],
        payload.get("radius", 3), payload.get("erase", False),
    )
    st.save_mask(delay=1.5)  # debounced: saves 1.5 s after the last brushstroke
    return {"ok": True}


@app.post("/api/spread_one")
def spread_one(payload: dict = Body(...)):
    """Propagate the active label from one slice to the next (single step).
    The frontend calls this in a loop so it can animate progress frame by frame."""
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    res = st.spread_one(
        payload["from_z"], payload["to_z"], payload["label"],
        gated=payload.get("gated", False),
        hu_lo=payload.get("hu_lo", 150),
        hu_hi=payload.get("hu_hi", 450),
    )
    st.save_mask(delay=1.5)
    return res


@app.post("/api/clear")
def clear(payload: dict = Body(...)):
    st = STATE["study"]
    _push_undo(st)
    st.clear_label(payload["label"])
    st.save_mask()
    return st.stats()


@app.post("/api/clear_all")
def clear_all():
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    _push_undo(st)
    st.mask.fill(0)
    st.save_mask()
    return st.stats()


@app.post("/api/erase_box")
def erase_box(payload: dict = Body(...)):
    """Erase a rectangular zone across a range of slices — for repetitive outliers
    that recur in the same spot on many slices. label=None wipes every label in
    the box; a given label wipes only that one. Undoable as a single step."""
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    try:
        z0, z1 = sorted((int(payload["z0"]), int(payload["z1"])))
        x0, x1 = sorted((int(payload["x0"]), int(payload["x1"])))
        y0, y1 = sorted((int(payload["y0"]), int(payload["y1"])))
    except (TypeError, KeyError, ValueError):
        return JSONResponse({"error": "invalid box coordinates"}, status_code=400)
    z0, z1 = max(0, z0), min(st.nz - 1, z1)
    x0, x1 = max(0, x0), min(st.nx - 1, x1)
    y0, y1 = max(0, y0), min(st.ny - 1, y1)
    if not payload.get("skip_undo"):     # frontend pushes one undo before a per-slice loop
        _push_undo(st)
    region = st.mask[z0:z1 + 1, y0:y1 + 1, x0:x1 + 1]
    label = payload.get("label")
    if label:
        erased = int((region == label).sum())
        region[region == label] = 0
    else:
        erased = int((region > 0).sum())
        region[:] = 0
    if not payload.get("skip_save"):     # skip the costly npz write until the last slice
        st.save_mask()
    # Keep per-slice calls cheap: do NOT compute full-volume label sums every slice
    # (that made batched erase far slower than propagation). Only the finalizing
    # call (skip_save falsey) returns the counts, once.
    res = {"erased": erased, "z_range": [z0, z1]}
    if not payload.get("skip_save"):
        res["labeled_voxels"] = _voxel_counts(st)
    return res


@app.post("/api/export")
def export(payload: dict = Body(...)):
    st = STATE["study"]
    out = payload.get("path", "labels.nii.gz")
    st.export_nifti(out, binary=payload.get("binary", False))
    return FileResponse(out, filename=os.path.basename(out))


@app.get("/api/labels")
def labels():
    return LABELS


@app.get("/api/qa")
def qa_report():
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study loaded"}, status_code=400)

    nz = st.nz
    spacing = st.vol.GetSpacing()          # (sx, sy, sz) in mm
    voxel_vol = spacing[0] * spacing[1] * spacing[2]

    # per-slice label presence  (list of lists)
    coverage = []
    for z in range(nz):
        present = [int(k) for k in LABELS if (st.mask[z] == k).any()]
        coverage.append(present)

    label_data = {}
    for k, name in LABELS.items():
        mask_k = st.mask == k
        voxel_count = int(mask_k.sum())
        slices_with = [z for z in range(nz) if mask_k[z].any()]

        gaps = []
        for i in range(len(slices_with) - 1):
            gap = slices_with[i + 1] - slices_with[i] - 1
            if gap > 1:
                gaps.append({"from": int(slices_with[i]),
                             "to": int(slices_with[i + 1]),
                             "size": int(gap)})

        representative = []
        if slices_with:
            step = max(1, len(slices_with) // 6)
            representative = [int(slices_with[i]) for i in range(0, len(slices_with), step)][:6]

        label_data[name] = {
            "id": int(k),
            "voxels": voxel_count,
            "volume_mm3": round(voxel_count * voxel_vol, 1),
            "slice_count": len(slices_with),
            "z_range": [int(slices_with[0]), int(slices_with[-1])] if slices_with else None,
            "gaps": gaps,
            "representative_slices": representative,
        }

    all_present = all(label_data[name]["voxels"] > 0 for name in LABELS.values())
    any_labeled = any(label_data[name]["voxels"] > 0 for name in LABELS.values())
    any_gaps = any(label_data[name]["gaps"] for name in LABELS.values()
                   if label_data[name]["voxels"] > 0)

    if any_labeled and not any_gaps:
        status = "ready"
    elif any_labeled and any_gaps:
        status = "gaps"
    elif not any_labeled:
        status = "empty"
    else:
        status = "incomplete"

    stats = st.stats()
    return {
        "shape": [int(st.nz), int(st.ny), int(st.nx)],
        "spacing": [round(float(s), 4) for s in spacing],
        "total_slices": int(nz),
        "total_labeled_slices": sum(1 for c in coverage if c),
        "all_labels_present": all_present,
        "any_gaps": any_gaps,
        "status": status,
        "labels": label_data,
        "coverage": coverage,
        "window": stats.get("window"),
    }


@app.get("/api/mesh")
def get_mesh():
    """Return per-label point clouds (centered, mm space) for the 3D visualizer."""
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    spacing = st.vol.GetSpacing()          # (sx, sy, sz) in mm
    all_coords = np.argwhere(st.mask > 0)
    if len(all_coords) == 0:
        return {}
    # world-space center (used to center the scene at the origin)
    cx = float(np.mean(all_coords[:, 2]) * spacing[0])
    cy = float(np.mean(all_coords[:, 1]) * spacing[1])
    cz = float(np.mean(all_coords[:, 0]) * spacing[2])
    result = {}
    for label_id, name in LABELS.items():
        coords = np.argwhere(st.mask == label_id)   # z, y, x
        if len(coords) == 0:
            continue
        step = max(1, len(coords) // 10000)
        coords = coords[::step]
        pts = np.column_stack([
            coords[:, 2] * spacing[0] - cx,
            coords[:, 1] * spacing[1] - cy,
            coords[:, 0] * spacing[2] - cz,
        ]).astype(np.float32)
        result[name] = {"pts": pts.flatten().tolist(), "n": int(len(pts)), "id": int(label_id)}
    return result


@app.post("/api/export_nnunet")
def export_nnunet(payload: dict = Body(...)):
    """Export current study as nnU-Net dataset (imagesTr/ + labelsTr/ + dataset.json)."""
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    out_dir = payload.get("output", "nnUNet_raw/Dataset001_Carotid")
    pid = payload.get("patient_id", "case_0000")
    os.makedirs(os.path.join(out_dir, "imagesTr"), exist_ok=True)
    os.makedirs(os.path.join(out_dir, "labelsTr"), exist_ok=True)
    img_path = os.path.join(out_dir, "imagesTr", f"{pid}_0000.nii.gz")
    lbl_path = os.path.join(out_dir, "labelsTr", f"{pid}.nii.gz")
    import SimpleITK as sitk
    sitk.WriteImage(st.vol, img_path)
    st.export_nifti(lbl_path, binary=False)
    ds_json = {
        "channel_names": {"0": "CT"},
        "labels": {"background": 0, **{v: int(k) for k, v in LABELS.items()}},
        "numTraining": len([f for f in os.listdir(os.path.join(out_dir, "labelsTr"))
                           if f.endswith(".nii.gz")]),
        "file_ending": ".nii.gz",
    }
    with open(os.path.join(out_dir, "dataset.json"), "w") as f:
        json.dump(ds_json, f, indent=2)
    return {"image": img_path, "label": lbl_path, "dataset_json": os.path.join(out_dir, "dataset.json")}


@app.post("/api/qa_csv")
def qa_csv(payload: dict = Body(...)):
    """Append/update a row in qa_status.csv for the current patient."""
    st = STATE["study"]
    if st is None:
        return JSONResponse({"error": "no study"}, status_code=400)
    pid = payload.get("patient_id", os.path.basename(st.dicom_dir))
    csv_path = payload.get("path", "qa_status.csv")
    spacing = st.vol.GetSpacing()
    hu_min, hu_max = int(st.arr.min()), int(st.arr.max())
    dicom_ok = "oui"
    hu_ok = "oui" if -1024 <= hu_min and hu_max <= 3071 else "non"
    annotation_ok = "oui" if any((st.mask == k).any() for k in LABELS) else "non"
    notes = payload.get("notes", "")
    row = {
        "patient_id": pid,
        "dicom_ok": dicom_ok,
        "hu_ok": hu_ok,
        "frangi_ok": "n/a",
        "annotation_ok": annotation_ok,
        "notes": notes,
    }
    rows = []
    if os.path.exists(csv_path):
        with open(csv_path, "r", newline="", encoding="utf-8") as f:
            reader = csv.DictReader(f)
            rows = [r for r in reader if r["patient_id"] != pid]
    rows.append(row)
    with open(csv_path, "w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=["patient_id", "dicom_ok", "hu_ok",
                                                "frangi_ok", "annotation_ok", "notes"])
        writer.writeheader()
        writer.writerows(rows)
    return row



@app.get("/api/browse_file")
async def browse_file():
    """Open a native file-picker and return the selected path."""
    import asyncio, subprocess
    def _dialog():
        try:
            cmd = (
                "Add-Type -AssemblyName System.Windows.Forms; "
                "[System.Windows.Forms.Application]::EnableVisualStyles(); "
                "$owner = New-Object System.Windows.Forms.Form; "
                "$owner.TopMost = $true; $owner.Opacity = 0; $owner.Show(); "
                "$d = New-Object System.Windows.Forms.OpenFileDialog; "
                "$d.Title = 'Select a DICOM file'; "
                "$d.Filter = 'DICOM files (*.dcm)|*.dcm|All files (*.*)|*.*'; "
                "if ($d.ShowDialog($owner) -eq 'OK') { $d.FileName } else { '' }"
            )
            r = subprocess.run(
                ["powershell", "-NoProfile", "-NonInteractive", "-Command", cmd],
                capture_output=True, text=True, timeout=300
            )
            return r.stdout.strip()
        except Exception:
            return ""
    path = await asyncio.get_event_loop().run_in_executor(None, _dialog)
    return {"path": path}


# Human-readable names for the most informative DICOM tags
_DICOM_TAG_NAMES = {
    "0008|0060": "Modality",
    "0008|0020": "Study date",
    "0008|0023": "Content date",
    "0008|0008": "Image type",
    "0008|0070": "Manufacturer",
    "0008|1090": "Model name",
    "0010|0010": "Patient name",
    "0010|0020": "Patient ID",
    "0010|0030": "Date of birth",
    "0010|0040": "Sex",
    "0018|0050": "Slice thickness (mm)",
    "0018|0060": "kVp",
    "0018|1164": "Pixel spacing",
    "0020|0013": "Instance number",
    "0020|0032": "Image position",
    "0020|0037": "Image orientation",
    "0020|000d": "Study UID",
    "0020|000e": "Series UID",
    "0028|0010": "Rows",
    "0028|0011": "Columns",
    "0028|0030": "Pixel spacing",
    "0028|0100": "Bits allocated",
    "0028|0101": "Bits stored",
    "0028|0103": "Pixel representation",
    "0028|1050": "Window centre",
    "0028|1051": "Window width",
    "0028|1052": "Rescale intercept",
    "0028|1053": "Rescale slope",
}


@app.post("/api/inspect_dcm")
def inspect_dcm(payload: dict = Body(...)):
    """Read one DICOM file and return its pixel image + metadata."""
    path = payload.get("path", "")
    file_count = None
    file_index = None
    if not path:
        st = STATE["study"]
        if st is None:
            return JSONResponse({"error": "no study loaded"}, status_code=400)
        files = getattr(st, "dcm_files", None)
        if not files:
            import SimpleITK as _sitk
            _r = _sitk.ImageSeriesReader()
            _ids = _r.GetGDCMSeriesIDs(st.dicom_dir)
            files = list(_r.GetGDCMSeriesFileNames(st.dicom_dir, _ids[0])) if _ids else []
        if not files:
            return JSONResponse({"error": "no DICOM files in loaded study"}, status_code=400)
        z = int(payload.get("z", len(files) // 2))
        z = max(0, min(len(files) - 1, z))
        path = files[z]
        file_count = len(files)
        file_index = z
    if not os.path.isfile(path):
        return JSONResponse({"error": f"File not found: {path}"}, status_code=400)
    try:
        import SimpleITK as sitk
        img = sitk.ReadImage(path)
        arr = sitk.GetArrayFromImage(img)
        # Single-file read may return 3-D; collapse to 2-D
        if arr.ndim == 3:
            arr = arr[arr.shape[0] // 2]
        hu_min, hu_max = int(arr.min()), int(arr.max())
        # Auto-window around soft tissue (keeps vessels visible)
        center = 200
        width  = 700
        lo, hi = center - width / 2, center + width / 2
        g8 = (np.clip((arr.astype(float) - lo) / (hi - lo), 0, 1) * 255).astype(np.uint8)
        buf = io.BytesIO()
        Image.fromarray(np.stack([g8, g8, g8], axis=-1)).save(buf, format="PNG")
        img_b64 = base64.b64encode(buf.getvalue()).decode()

        # Collect all metadata
        raw_meta = {}
        for k in img.GetMetaDataKeys():
            try:
                v = img.GetMetaData(k).strip()
                if v:
                    raw_meta[k] = v
            except Exception:
                pass

        # Build named + all-tags lists
        named = []
        for tag, label in _DICOM_TAG_NAMES.items():
            if tag in raw_meta:
                named.append({"tag": tag, "label": label, "value": raw_meta[tag]})

        all_tags = [
            {"tag": k, "value": v}
            for k, v in sorted(raw_meta.items())
            if len(v) < 300
        ]

        spacing = list(img.GetSpacing())
        return {
            "image":      img_b64,
            "shape":      list(arr.shape),
            "hu_min":     hu_min,
            "hu_max":     hu_max,
            "spacing":    [round(s, 4) for s in spacing],
            "named":      named,
            "all_tags":   all_tags,
            "file_count": file_count,
            "file_index": file_index,
        }
    except Exception as e:
        return JSONResponse({"error": str(e)}, status_code=400)


# serve the frontend
app.mount("/", StaticFiles(directory=".", html=True), name="static")
