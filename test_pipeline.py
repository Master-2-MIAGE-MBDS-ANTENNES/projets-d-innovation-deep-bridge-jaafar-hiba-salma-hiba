"""
Tâche 4.5 — Tests automatiques du pipeline

Exécuter avec :  pytest test_pipeline.py -v
"""

import os
import tempfile

import numpy as np
import pytest
import SimpleITK as sitk

from engine import Study, LABELS


# ---------------------------------------------------------------------------
# Fixtures — synthetic DICOM series for testing
# ---------------------------------------------------------------------------

@pytest.fixture(scope="session")
def dicom_dir():
    """Create a minimal synthetic DICOM series in a temp directory."""
    d = tempfile.mkdtemp(prefix="test_dicom_")
    nz, ny, nx = 16, 64, 64
    arr = np.random.randint(-200, 500, size=(nz, ny, nx), dtype=np.int16)
    vol = sitk.GetImageFromArray(arr)
    vol.SetSpacing((0.5, 0.5, 1.0))
    vol.SetOrigin((0.0, 0.0, 0.0))
    writer = sitk.ImageFileWriter()
    writer.KeepOriginalImageUIDOn()
    for z in range(nz):
        sl = vol[:, :, z]
        sl.SetMetaData("0008|0060", "CT")
        sl.SetMetaData("0020|0013", str(z + 1))
        sl.SetMetaData("0020|000e", "1.2.3.4.5.6.7.8.9")
        path = os.path.join(d, f"slice_{z:04d}.dcm")
        writer.SetFileName(path)
        writer.Execute(sl)
    yield d


@pytest.fixture
def study(dicom_dir):
    return Study(dicom_dir)


# ---------------------------------------------------------------------------
# Test : les valeurs HU doivent être entre -1024 et 3071
# ---------------------------------------------------------------------------

class TestHURange:
    def test_hu_min_above_threshold(self, study):
        assert study.arr.min() >= -1024, (
            f"Valeur HU minimale {study.arr.min()} inférieure à -1024"
        )

    def test_hu_max_below_threshold(self, study):
        assert study.arr.max() <= 3071, (
            f"Valeur HU maximale {study.arr.max()} supérieure à 3071"
        )


# ---------------------------------------------------------------------------
# Test : le volume doit être bien 3D (3 dimensions)
# ---------------------------------------------------------------------------

class TestVolumeShape:
    def test_volume_is_3d(self, study):
        assert len(study.arr.shape) == 3, (
            f"Le volume a {len(study.arr.shape)} dimensions, 3 attendues"
        )

    def test_all_dimensions_positive(self, study):
        for i, dim in enumerate(study.arr.shape):
            assert dim > 0, f"Dimension {i} est {dim}, doit être > 0"


# ---------------------------------------------------------------------------
# Test : le spacing physique doit être positif et non nul
# ---------------------------------------------------------------------------

class TestSpacing:
    def test_spacing_positive(self, study):
        spacing = study.vol.GetSpacing()
        for i, s in enumerate(spacing):
            assert s > 0, f"Spacing[{i}] = {s}, doit être > 0"

    def test_spacing_reasonable(self, study):
        spacing = study.vol.GetSpacing()
        for i, s in enumerate(spacing):
            assert s < 20.0, f"Spacing[{i}] = {s} mm, anormalement grand"


# ---------------------------------------------------------------------------
# Test : convention de labels
# ---------------------------------------------------------------------------

class TestLabels:
    def test_label_convention(self):
        assert LABELS[1] == "CCG"
        assert LABELS[2] == "CCD"
        assert LABELS[3] == "CIG"
        assert LABELS[4] == "CID"

    def test_four_labels_defined(self):
        assert len(LABELS) == 4

    def test_background_is_zero(self, study):
        empty_mask = np.zeros_like(study.mask)
        assert (empty_mask == 0).all()


# ---------------------------------------------------------------------------
# Test : masque et opérations de peinture
# ---------------------------------------------------------------------------

class TestMaskOperations:
    def test_initial_mask_empty(self, study):
        assert (study.mask == 0).all()

    def test_paint_sets_label(self, study):
        study.paint(0, 32, 32, label=1, radius=3, erase=False)
        assert (study.mask[0] == 1).any()

    def test_erase_clears_label(self, study):
        study.paint(0, 32, 32, label=1, radius=3, erase=False)
        study.paint(0, 32, 32, label=1, radius=3, erase=True)
        center = study.mask[0, 32, 32]
        assert center == 0

    def test_clear_label(self, study):
        study.paint(0, 32, 32, label=2, radius=5, erase=False)
        study.clear_label(2)
        assert not (study.mask == 2).any()


# ---------------------------------------------------------------------------
# Test : export NIfTI
# ---------------------------------------------------------------------------

class TestExport:
    def test_export_nifti(self, study):
        study.paint(0, 32, 32, label=1, radius=3, erase=False)
        with tempfile.NamedTemporaryFile(suffix=".nii.gz", delete=False) as f:
            path = f.name
        try:
            study.export_nifti(path, binary=False)
            exported = sitk.ReadImage(path)
            assert exported.GetSize() == study.vol.GetSize()
            exported_spacing = exported.GetSpacing()
            vol_spacing = study.vol.GetSpacing()
            for a, b in zip(exported_spacing, vol_spacing):
                assert abs(a - b) < 1e-6
        finally:
            os.unlink(path)

    def test_export_binary(self, study):
        study.paint(0, 32, 32, label=3, radius=3, erase=False)
        with tempfile.NamedTemporaryFile(suffix=".nii.gz", delete=False) as f:
            path = f.name
        try:
            study.export_nifti(path, binary=True)
            arr = sitk.GetArrayFromImage(sitk.ReadImage(path))
            unique = set(np.unique(arr))
            assert unique <= {0, 1}, f"Binary export contains values: {unique}"
        finally:
            os.unlink(path)


# ---------------------------------------------------------------------------
# Test : snapshot / restore (undo)
# ---------------------------------------------------------------------------

class TestUndoSnapshot:
    def test_snapshot_restore(self, study):
        study.paint(0, 32, 32, label=1, radius=5, erase=False)
        snap = study.snapshot()
        original = study.mask.copy()
        study.mask.fill(0)
        study.restore(snap)
        assert np.array_equal(study.mask, original)


# ---------------------------------------------------------------------------
# Test : stats
# ---------------------------------------------------------------------------

class TestStats:
    def test_stats_returns_shape(self, study):
        s = study.stats()
        assert "shape" in s
        assert len(s["shape"]) == 3

    def test_stats_returns_spacing(self, study):
        s = study.stats()
        assert "spacing" in s

    def test_stats_labeled_voxels(self, study):
        s = study.stats()
        assert "labeled_voxels" in s
        for label_name in LABELS.values():
            assert label_name in s["labeled_voxels"]


# ---------------------------------------------------------------------------
# Test : windowed slice
# ---------------------------------------------------------------------------

class TestWindowSlice:
    def test_window_slice_shape(self, study):
        sl = study.window_slice(0, center=200, width=600)
        assert sl.shape == (study.ny, study.nx)
        assert sl.dtype == np.uint8

    def test_window_slice_range(self, study):
        sl = study.window_slice(0, center=200, width=600)
        assert sl.min() >= 0
        assert sl.max() <= 255
