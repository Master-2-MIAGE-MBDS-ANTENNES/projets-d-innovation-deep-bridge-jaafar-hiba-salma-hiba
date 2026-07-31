"""
Carotid labeling engine.
Loads a DICOM series, serves windowed slices,
supports manual brush edits, exports an nnU-Net compatible NIfTI mask.

Convention d'annotation (Tâche 4.2) :
    1 = Carotide commune gauche  (CCG)
    2 = Carotide commune droite  (CCD)
    3 = Carotide interne gauche  (CIG)
    4 = Carotide interne droite  (CID)
    0 = Fond (background)
Inversion latérale : le côté DROIT du patient apparaît à GAUCHE de l'écran.
"""

import os
import threading
import numpy as np
import SimpleITK as sitk

MASK_FILE = ".carotid_labels.npz"

LABELS = {
    1: "CCG",
    2: "CCD",
    3: "CIG",
    4: "CID",
}


class Study:
    def __init__(self, dicom_dir):
        reader = sitk.ImageSeriesReader()
        ids = reader.GetGDCMSeriesIDs(dicom_dir)
        if not ids:
            # Try immediate subdirectories — handles the case where the user selects
            # the parent UID folder instead of the actual DICOM subfolder
            for sub in sorted(os.listdir(dicom_dir)):
                subpath = os.path.join(dicom_dir, sub)
                if os.path.isdir(subpath):
                    ids = reader.GetGDCMSeriesIDs(subpath)
                    if ids:
                        dicom_dir = subpath
                        break
        if not ids:
            raise ValueError("No DICOM series found in folder")
        fnames = reader.GetGDCMSeriesFileNames(dicom_dir, ids[0])
        reader.SetFileNames(fnames)
        self.dcm_files = list(fnames)
        self.vol = reader.Execute()                       # HU, rescale applied
        self.arr = sitk.GetArrayFromImage(self.vol)       # z, y, x
        self.nz, self.ny, self.nx = self.arr.shape
        # mask holds the integer label per voxel, 0 = background
        self.mask = np.zeros(self.arr.shape, dtype=np.uint8)
        self.dicom_dir = dicom_dir
        self._mask_path = os.path.join(dicom_dir, MASK_FILE)
        self._save_timer = None
        self.restored_voxels = self._load_saved_mask()

    # ---- persistence -----------------------------------------------------
    def _load_saved_mask(self):
        if not os.path.exists(self._mask_path):
            return 0
        try:
            data = np.load(self._mask_path)
            m = data["mask"]
            if m.shape == self.arr.shape:
                self.mask = m
                return int((m > 0).sum())
        except Exception:
            pass
        return 0

    def save_mask(self, delay=0.0):
        if self._save_timer is not None:
            self._save_timer.cancel()
        if delay > 0:
            self._save_timer = threading.Timer(delay, self._do_save)
            self._save_timer.daemon = True
            self._save_timer.start()
        else:
            self._do_save()

    def _do_save(self):
        try:
            np.savez_compressed(self._mask_path, mask=self.mask)
        except Exception:
            pass

    def snapshot(self):
        """Sparse snapshot of current mask (for undo)."""
        coords = np.argwhere(self.mask > 0)
        if len(coords) == 0:
            return None, None
        vals = self.mask[coords[:, 0], coords[:, 1], coords[:, 2]].copy()
        return coords.copy(), vals

    def restore(self, snap):
        """Restore mask from a sparse snapshot."""
        coords, vals = snap
        self.mask.fill(0)
        if coords is not None and len(coords) > 0:
            self.mask[coords[:, 0], coords[:, 1], coords[:, 2]] = vals

    # ---- viewing ----------------------------------------------------------
    def window_slice(self, z, center=200, width=600):
        """Return an 8 bit windowed grayscale slice (for display)."""
        z = int(np.clip(z, 0, self.nz - 1))
        lo, hi = center - width / 2, center + width / 2
        sl = np.clip((self.arr[z] - lo) / (hi - lo), 0, 1)
        return (sl * 255).astype(np.uint8)

    def mask_slice(self, z):
        z = int(np.clip(z, 0, self.nz - 1))
        return self.mask[z]

    # ---- manual correction ----------------------------------------------
    def paint(self, z, x, y, label, radius=3, erase=False):
        """Brush a disk on one slice. erase=True clears to background."""
        z = int(z)
        yy, xx = np.ogrid[-radius:radius + 1, -radius:radius + 1]
        disk = xx * xx + yy * yy <= radius * radius
        y0, y1 = max(0, y - radius), min(self.ny, y + radius + 1)
        x0, x1 = max(0, x - radius), min(self.nx, x + radius + 1)
        dy0, dx0 = y0 - (y - radius), x0 - (x - radius)
        sub = disk[dy0:dy0 + (y1 - y0), dx0:dx0 + (x1 - x0)]
        region = self.mask[z, y0:y1, x0:x1]
        region[sub] = 0 if erase else label
        self.mask[z, y0:y1, x0:x1] = region

    def _dilate2d(self, m, iters=1):
        """Cheap 4-neighbour binary dilation (no scipy dependency)."""
        out = m
        for _ in range(iters):
            d = out.copy()
            d[1:, :] |= out[:-1, :]
            d[:-1, :] |= out[1:, :]
            d[:, 1:] |= out[:, :-1]
            d[:, :-1] |= out[:, 1:]
            out = d
        return out

    def _centroid(self, m):
        ys, xs = np.where(m)
        if len(ys) == 0:
            return None
        return (float(ys.mean()), float(xs.mean()))

    def _flood_component(self, band, seed, max_iter=80):
        """Connected component of `band` that contains `seed`, by morphological
        reconstruction (region grow limited to the HU band). Returns
        (blob, converged); converged=False means it kept spreading past the
        iteration cap — a sign the mask has leaked out of the vessel."""
        blob = seed & band
        if not blob.any():
            return blob, True
        for _ in range(max_iter):
            grown = self._dilate2d(blob, 1) & band
            if int(grown.sum()) == int(blob.sum()):
                return grown, True
            blob = grown
        return blob, False

    def spread_one(self, from_z, to_z, label, gated=False, hu_lo=150, hu_hi=450,
                   autocorrect=True, max_area_ratio=4.0, max_shift=10.0, prox=6):
        """
        Propagate one label from slice from_z onto slice to_z (one step).

        gated=False : stamp the exact 2D footprint (fast, predictable copy).
        gated=True  : lock onto the bright lumen. The region is re-grown as the
                      connected component of the HU band [hu_lo, hu_hi] that sits
                      under the previous mask (autocorrect: this re-centres the
                      mask on the carotid each slice, so it follows the vessel as
                      it drifts instead of blindly copying). If the tracked blob
                      cannot be found, balloons past `max_area_ratio` (leak into
                      bone/soft tissue), or its centroid jumps more than
                      `max_shift` px, the vessel is considered lost.

        Never overwrites voxels already assigned to another label.
        Returns {"filled": int, "status": "ok"|"lost"|"empty"|"edge",
                 "cx": float|None, "cy": float|None}.
        """
        from_z, to_z = int(from_z), int(to_z)
        if not (0 <= from_z < self.nz and 0 <= to_z < self.nz):
            return {"filled": 0, "status": "edge", "cx": None, "cy": None}
        prev = self.mask[from_z] == label
        if not prev.any():
            return {"filled": 0, "status": "empty", "cx": None, "cy": None}

        status = "ok"
        if not gated:
            region = prev
        else:
            band = (self.arr[to_z] >= hu_lo) & (self.arr[to_z] <= hu_hi)
            seed = prev & band
            if not seed.any():
                seed = self._dilate2d(prev, 2) & band      # allow a small drift
            if not seed.any():
                return {"filled": 0, "status": "lost", "cx": None, "cy": None}
            if autocorrect:
                # Proximity constraint: a vessel only moves a little between
                # adjacent slices, so restrict the region-grow DOMAIN to within
                # `prox` px of the previous mask. The grown blob then physically
                # cannot reach a nearby-but-separate bright structure (bone, jugular),
                # which is the "goes beyond its part" leak.
                domain = band & self._dilate2d(prev, prox)
                blob, _ = self._flood_component(domain, seed)
                prev_area, area = int(prev.sum()), int(blob.sum())
                leaked = (prev_area > 0 and area > max_area_ratio * prev_area and area > 120)
                pc, bc = self._centroid(prev), self._centroid(blob)
                jumped = (pc and bc and
                          ((pc[0] - bc[0]) ** 2 + (pc[1] - bc[1]) ** 2) ** 0.5 > max_shift)
                if leaked or jumped or area == 0:
                    return {"filled": 0, "status": "lost", "cx": None, "cy": None}
                region = blob
            else:
                region = self._dilate2d(prev, 1) & band

        target = self.mask[to_z]
        paint = region & (target == 0)
        target[paint] = label
        c = self._centroid(region)
        cy, cx = (c[0], c[1]) if c else (None, None)
        return {"filled": int(paint.sum()), "status": status, "cx": cx, "cy": cy}

    def clear_label(self, label):
        self.mask[self.mask == label] = 0

    # ---- export -----------------------------------------------------------
    def export_nifti(self, path, binary=False):
        """
        Write mask as NIfTI with the exact geometry of the CT volume.
        binary=True collapses all carotid labels to 1 (single foreground class).
        """
        out = (self.mask > 0).astype(np.uint8) if binary else self.mask
        img = sitk.GetImageFromArray(out)
        img.CopyInformation(self.vol)            # spacing, origin, direction
        sitk.WriteImage(img, path)
        return path

    def stats(self):
        flat = self.arr.ravel()
        # Soft-tissue focused range: excludes air AND dense bone
        # so the median lands on actual tissue (~30-60 HU) like RadiAnt's default
        soft = flat[(flat > -200) & (flat < 300)]
        if soft.size > 10_000:
            sample = soft[::max(1, soft.size // 100_000)]
            center = int(np.median(sample))
        else:
            center = 40
        width = 350   # standard soft-tissue window; vessels (~200-400 HU) appear bright
        return {
            "shape": [int(self.nz), int(self.ny), int(self.nx)],
            "spacing": list(self.vol.GetSpacing()),
            "labeled_voxels": {
                LABELS[k]: int((self.mask == k).sum()) for k in LABELS
            },
            "window": {"center": center, "width": width},
            "restored_voxels": self.restored_voxels,
        }
