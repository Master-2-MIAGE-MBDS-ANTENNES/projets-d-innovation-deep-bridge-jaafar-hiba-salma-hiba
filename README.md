# Carotid Labeler

Fast semi-automatic labeling tool for cervical and cerebral carotid arteries on
CT angiography, producing nnU-Net ready masks. Built around one idea: the
contrast-filled lumen is bright, so one click can grow a vessel across hundreds
of slices instead of painting each one by hand.

## Why this is fast

A human painting a 1000-slice neck CTA by hand is roughly a day per patient.
Here the workflow is:

1. Click once inside the carotid lumen in the neck.
2. A 3D region grow climbs the bright vessel slice by slice and stops at bone.
3. The annotator only corrects the hard 10 percent (the skull-base siphon, where
   bone and contrast have similar density).
4. Export a NIfTI mask whose geometry matches the CT exactly.

Validated on a real 1059-slice TSA study: one seed grew a clean carotid mask
across 240 slices without leaking into bone.

## Labels

| value | name  | meaning                  |
|-------|-------|--------------------------|
| 1     | R-CCA | right common carotid     |
| 2     | L-CCA | left common carotid      |
| 3     | R-ICA | right internal carotid   |
| 4     | L-ICA | left internal carotid    |

Lateral inversion rule from the protocol: patient RIGHT is on the LEFT of the
screen. The viewer prints this reminder on every slice.

## Run locally

```bash
cd backend
pip install -r ../requirements.txt
uvicorn app:app --reload --port 8000
```

Open http://localhost:8000, paste the path to a DICOM folder (the folder that
holds the .dcm files for one series), click Load series.

## Controls

| action            | how                                  |
|-------------------|--------------------------------------|
| scroll slices     | mouse wheel, or arrow up / down      |
| pick label        | click label, or keys 1 to 4          |
| seed grow         | Seed mode, click inside the vessel   |
| manual correct    | Brush mode, drag                     |
| erase             | Erase mode, drag                     |
| window / contrast | center and width sliders             |
| export            | multi-label or binary .nii.gz        |

## Tuning the grow

The grow keeps voxels in an HU band, default 150 to 450. Contrast lumen sits in
that band, bone is denser and gets excluded. If a faint vessel is missed, raise
the upper bound a little. If the grow leaks into bone, you seeded too close to
bone or the upper bound is too high.

For the skull-base internal carotid (the comma / siphon inside the petrous bone)
thresholding alone is unreliable. Use the brush there, or add a Frangi
vesselness pre-filter (see roadmap).

## nnU-Net handoff

```
nnUNet_raw/Dataset001_Carotid/
  imagesTr/patient001_0000.nii.gz   <- convert the CT series once with SimpleITK
  labelsTr/patient001.nii.gz        <- the export from this tool
```

Both files come from SimpleITK with identical spacing, origin, and direction, so
they align voxel for voxel.

## Roadmap: internal now, SaaS later

This runs on one machine today. The path to a sellable product keeps the same
engine and backend:

Phase 1 (this build): single user, local, one study at a time, file export.

Phase 2 (better masks): add a Frangi vesselness filter and a centerline-guided
grow so the skull-base ICA needs almost no manual cleanup. This is the quality
moat.

Phase 3 (multi-user): add login, a Postgres table for studies and annotations,
per-annotator audit trail, and the document's QA review step (annotator submits,
reviewer approves or rejects). The FastAPI backend stays, you add auth and a DB.

Phase 4 (SaaS): object storage for studies, per-seat billing, a project /
dataset model so each customer labels their own data. Deploy the same container
behind a load balancer.

Nothing in phase 1 is thrown away. The seed-grow engine in engine.py is the part
customers pay for.
```
