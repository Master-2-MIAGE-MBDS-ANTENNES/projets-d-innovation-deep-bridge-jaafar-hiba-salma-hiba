"""
Tâche 4.3 — Conversion DICOM → nnU-Net

Parcourt un dossier racine contenant des sous-dossiers patients (chacun
avec des fichiers DICOM + un masque .carotid_labels.npz), et produit
la structure nnU-Net standard :

    nnUNet_raw/Dataset001_Carotid/
        imagesTr/
            case_0000_0000.nii.gz
            case_0001_0000.nii.gz
            ...
        labelsTr/
            case_0000.nii.gz
            case_0001.nii.gz
            ...
        dataset.json

Usage :
    python convert_nnunet.py <dossier_patients> [--output <dossier_sortie>]
"""

import argparse
import json
import os
import sys

import numpy as np
import SimpleITK as sitk

MASK_FILE = ".carotid_labels.npz"

LABELS = {
    0: "background",
    1: "CCG",
    2: "CCD",
    3: "CIG",
    4: "CID",
}


def find_patient_dirs(root):
    patients = []
    for name in sorted(os.listdir(root)):
        d = os.path.join(root, name)
        if not os.path.isdir(d):
            continue
        reader = sitk.ImageSeriesReader()
        ids = reader.GetGDCMSeriesIDs(d)
        if ids:
            patients.append(d)
    return patients


def convert_patient(dicom_dir, out_dir, case_id):
    reader = sitk.ImageSeriesReader()
    ids = reader.GetGDCMSeriesIDs(dicom_dir)
    fnames = reader.GetGDCMSeriesFileNames(dicom_dir, ids[0])
    reader.SetFileNames(fnames)
    vol = reader.Execute()

    img_path = os.path.join(out_dir, "imagesTr", f"{case_id}_0000.nii.gz")
    sitk.WriteImage(vol, img_path)

    mask_path = os.path.join(dicom_dir, MASK_FILE)
    arr = sitk.GetArrayFromImage(vol)
    if os.path.exists(mask_path):
        data = np.load(mask_path)
        mask = data["mask"]
        if mask.shape != arr.shape:
            print(f"  ATTENTION : forme du masque incompatible pour {dicom_dir}, masque vide utilisé")
            mask = np.zeros(arr.shape, dtype=np.uint8)
    else:
        print(f"  Pas de masque trouvé pour {dicom_dir}, masque vide créé")
        mask = np.zeros(arr.shape, dtype=np.uint8)

    lbl_img = sitk.GetImageFromArray(mask)
    lbl_img.CopyInformation(vol)
    lbl_path = os.path.join(out_dir, "labelsTr", f"{case_id}.nii.gz")
    sitk.WriteImage(lbl_img, lbl_path)

    return img_path, lbl_path


def main():
    parser = argparse.ArgumentParser(description="Conversion DICOM → nnU-Net")
    parser.add_argument("patients_dir", help="Dossier racine contenant les sous-dossiers patients")
    parser.add_argument("--output", default="nnUNet_raw/Dataset001_Carotid",
                        help="Dossier de sortie nnU-Net (défaut: nnUNet_raw/Dataset001_Carotid)")
    args = parser.parse_args()

    if not os.path.isdir(args.patients_dir):
        print(f"Erreur : {args.patients_dir} n'est pas un dossier valide")
        sys.exit(1)

    patients = find_patient_dirs(args.patients_dir)
    if not patients:
        print("Aucun dossier DICOM trouvé.")
        sys.exit(1)

    os.makedirs(os.path.join(args.output, "imagesTr"), exist_ok=True)
    os.makedirs(os.path.join(args.output, "labelsTr"), exist_ok=True)

    print(f"Patients trouvés : {len(patients)}")
    for i, pdir in enumerate(patients):
        case_id = f"case_{i:04d}"
        print(f"  [{i+1}/{len(patients)}] {os.path.basename(pdir)} → {case_id}")
        convert_patient(pdir, args.output, case_id)

    num_training = len([f for f in os.listdir(os.path.join(args.output, "labelsTr"))
                        if f.endswith(".nii.gz")])
    dataset = {
        "channel_names": {"0": "CT"},
        "labels": {v: k for k, v in LABELS.items()},
        "numTraining": num_training,
        "file_ending": ".nii.gz",
    }
    ds_path = os.path.join(args.output, "dataset.json")
    with open(ds_path, "w", encoding="utf-8") as f:
        json.dump(dataset, f, indent=2, ensure_ascii=False)

    print(f"\nTerminé ! {num_training} patients convertis.")
    print(f"  imagesTr/ : {os.path.join(args.output, 'imagesTr')}")
    print(f"  labelsTr/ : {os.path.join(args.output, 'labelsTr')}")
    print(f"  dataset.json : {ds_path}")


if __name__ == "__main__":
    main()
