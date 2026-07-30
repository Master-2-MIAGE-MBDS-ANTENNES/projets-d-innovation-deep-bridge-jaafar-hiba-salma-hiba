import os
import glob
import numpy as np
import nibabel as nib
from scipy.spatial.distance import directed_hausdorff
import csv

def compute_metrics(gt_mask, pred_mask):
    """
    Computes Dice, Precision, Recall, and Hausdorff95.
    Both masks should be binary numpy arrays.
    """
    # Dice
    intersection = np.logical_and(gt_mask, pred_mask).sum()
    sum_masks = gt_mask.sum() + pred_mask.sum()
    dice = 2.0 * intersection / sum_masks if sum_masks > 0 else 1.0

    # Precision & Recall
    precision = intersection / pred_mask.sum() if pred_mask.sum() > 0 else 1.0
    recall = intersection / gt_mask.sum() if gt_mask.sum() > 0 else 1.0

    # HD95 (approximation using scipy directed_hausdorff, ideally use MONAI or SimpleITK)
    # We take a small sample if the mask is large to avoid OOM in pure scipy
    gt_points = np.argwhere(gt_mask)
    pred_points = np.argwhere(pred_mask)
    
    if len(gt_points) == 0 and len(pred_points) == 0:
        hd = 0.0
    elif len(gt_points) == 0 or len(pred_points) == 0:
        hd = float('inf')
    else:
        # Subsample for speed if necessary
        if len(gt_points) > 10000:
            gt_points = gt_points[np.random.choice(len(gt_points), 10000, replace=False)]
        if len(pred_points) > 10000:
            pred_points = pred_points[np.random.choice(len(pred_points), 10000, replace=False)]
            
        hd_1 = directed_hausdorff(gt_points, pred_points)[0]
        hd_2 = directed_hausdorff(pred_points, gt_points)[0]
        hd = max(hd_1, hd_2)

    return dice, precision, recall, hd

def main():
    print("=== DeepBridge AI Validation Dashboard ===")
    
    gt_dir = input("Enter path to Ground Truth NIfTI directory (e.g. nnUNet_raw/Dataset100_Carotids/labelsTs): ").strip()
    pred_dir = input("Enter path to AI Predictions NIfTI directory: ").strip()
    output_csv = input("Enter output CSV path (e.g. validation_report.csv): ").strip()

    if not os.path.exists(gt_dir) or not os.path.exists(pred_dir):
        print("Error: Invalid directories.")
        return

    gt_files = sorted(glob.glob(os.path.join(gt_dir, "*.nii.gz")))
    
    results = []

    for gt_path in gt_files:
        filename = os.path.basename(gt_path)
        pred_path = os.path.join(pred_dir, filename)

        if not os.path.exists(pred_path):
            print(f"Warning: Prediction not found for {filename}")
            continue

        print(f"Processing {filename}...")
        
        gt_img = nib.load(gt_path)
        pred_img = nib.load(pred_path)

        gt_mask = gt_img.get_fdata() > 0
        pred_mask = pred_img.get_fdata() > 0

        dice, precision, recall, hd = compute_metrics(gt_mask, pred_mask)
        
        results.append({
            'Patient': filename.replace('.nii.gz', ''),
            'Dice': dice,
            'Precision': precision,
            'Recall': recall,
            'Hausdorff_Dist': hd
        })

    if results:
        with open(output_csv, 'w', newline='') as csvfile:
            fieldnames = ['Patient', 'Dice', 'Precision', 'Recall', 'Hausdorff_Dist']
            writer = csv.DictWriter(csvfile, fieldnames=fieldnames)
            
            writer.writeheader()
            for r in results:
                writer.writerow(r)
        
        avg_dice = np.mean([r['Dice'] for r in results])
        print(f"\nValidation complete! Results saved to {output_csv}")
        print(f"Average Dice Score: {avg_dice:.4f}")
    else:
        print("No matching files processed.")

if __name__ == "__main__":
    main()
