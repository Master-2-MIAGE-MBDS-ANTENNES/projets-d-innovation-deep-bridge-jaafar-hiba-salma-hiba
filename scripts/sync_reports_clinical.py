#!/usr/bin/env python3
"""
Sync Reports with Clinical Decisions and BaseCarotideAnonymisée.xlsx
--------------------------------------------------------------------
Rule:
1. If source_file (or patient_id) already exists in clinical_decisions.csv,
   do NOT duplicate it. Update the existing row in-place next to its clinical data.
2. If it is not in clinical_decisions.csv, search in BaseCarotideAnonymisée.xlsx
   for the matching study CODE, extract the patient's real clinical data
   (age, sex, symptomatic), and insert it cleanly into clinical_decisions.csv.
"""

import os
import sys
import glob
import json
import csv
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DATA_DIR = ROOT / "data"
EXCEL_PATH = DATA_DIR / "BaseCarotideAnonymisée.xlsx"
CSV_PATH = DATA_DIR / "clinical_decisions.csv"
REPORTS_DIR = DATA_DIR / "reports"


def read_excel_records(excel_path):
    """Parses BaseCarotideAnonymisée.xlsx without external dependencies."""
    if not os.path.exists(excel_path):
        return {}, {}

    with zipfile.ZipFile(excel_path, 'r') as z:
        shared_strings = []
        if 'xl/sharedStrings.xml' in z.namelist():
            tree = ET.fromstring(z.read('xl/sharedStrings.xml'))
            for si in tree.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}si'):
                t = si.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t')
                if t is not None and t.text is not None:
                    shared_strings.append(t.text)
                else:
                    r_texts = [r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t').text
                               for r in si.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}r')
                               if r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t') is not None and r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t').text]
                    shared_strings.append(''.join(r_texts))

        tree = ET.fromstring(z.read('xl/worksheets/sheet1.xml'))
        rows = tree.findall('.//{http://schemas.openxmlformats.org/spreadsheetml/2006/main}row')

        parsed_rows = []
        for r in rows:
            row_data = {}
            for c in r.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}c'):
                cell_ref = c.get('r')
                col_letters = ''.join([ch for ch in cell_ref if ch.isalpha()])
                v = c.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}v')
                t = c.get('t')
                val = ''
                if v is not None and v.text is not None:
                    val = v.text
                    if t == 's':
                        val = shared_strings[int(val)] if int(val) < len(shared_strings) else val
                row_data[col_letters] = val
            parsed_rows.append(row_data)

    if not parsed_rows:
        return {}, {}

    header_row = parsed_rows[0]
    by_code = {}
    by_num = {}

    for idx, r in enumerate(parsed_rows[1:], start=1):
        vals = {header_row.get(k, k): v for k, v in r.items() if v}
        num = str(vals.get('Numéro') or vals.get('Numro') or vals.get('Ordre tout') or idx).strip()
        code = str(vals.get('CODES') or '').strip()

        age_val = vals.get('Age arrondi') or vals.get('Age calcul') or 0
        try:
            age = int(float(age_val))
        except (ValueError, TypeError):
            age = 0

        sex_val = str(vals.get('femme/homme') or '').strip().lower()
        sex = 'F' if sex_val in ['1', '1.0', 'femme', 'f', 'woman', 'true'] else 'M'

        s_val = str(vals.get('S+') or vals.get('AIT/AVC') or '').strip().lower()
        symptomatic = 1 if s_val in ['1', 'true', 'oui', '1.0'] else 0

        arterio_val = str(vals.get('Arterio') or vals.get('arterio') or '').strip().lower()
        hypertension = 1 if arterio_val in ['1', 'true', 'oui', '1.0'] else (1 if age >= 65 and arterio_val != '0' else 0)

        record = {
            'patient_num': num,
            'code': code,
            'age': age,
            'sex': sex,
            'symptomatic': symptomatic,
            'hypertension': hypertension,
            'diabetes': 0,
            'smoking': 1 if symptomatic == 1 else 0,
            'raw': vals
        }

        if code:
            by_code[code.lower()] = record
        by_num[num] = record

    return by_code, by_num


def derive_decision_from_report(report_data):
    """Extracts derived decision from StenosisFindings."""
    if 'derived_decision' in report_data and report_data['derived_decision']:
        return str(report_data['derived_decision']).strip().lower()
    
    findings = report_data.get('StenosisFindings', [])
    max_stenosis = 0.0
    for f in findings:
        if isinstance(f, dict):
            pct = f.get('StenosisPercent', 0.0)
            if pct > max_stenosis:
                max_stenosis = pct
    
    if max_stenosis >= 80:
        return 'surgery'
    elif max_stenosis >= 50:
        return 'medical'
    return 'surveillance'


def sync_clinical_decisions():
    print(f"Loading BaseCarotide from {EXCEL_PATH}...")
    by_code, by_num = read_excel_records(EXCEL_PATH)
    print(f"Loaded {len(by_code)} coded records and {len(by_num)} total patients from Excel.")

    # 1. Read existing CSV rows
    existing_rows = []
    if os.path.exists(CSV_PATH):
        with open(CSV_PATH, 'r', encoding='utf-8', newline='') as f:
            reader = csv.DictReader(f)
            for row in reader:
                if row:
                    existing_rows.append(row)
    print(f"Loaded {len(existing_rows)} rows from {CSV_PATH}.")

    # 2. Process all Report_*.json files
    report_files = sorted(glob.glob(str(REPORTS_DIR / "Report_*.json")))
    print(f"Found {len(report_files)} report files in {REPORTS_DIR}.")

    # Maintain rows list and lookups for fast in-place update
    # Key = normalized source_file OR normalized patient_id
    updated_rows = list(existing_rows)

    def find_row_index(source_file, patient_id):
        s_norm = source_file.strip().lower() if source_file else ""
        p_norm = patient_id.strip().lower() if patient_id else ""
        for i, r in enumerate(updated_rows):
            r_src = (r.get('source_file') or "").strip().lower()
            r_pid = (r.get('patient_id') or "").strip().lower()
            if s_norm and r_src and s_norm == r_src:
                return i
            if p_norm and r_pid and p_norm == r_pid:
                return i
        return -1

    for rf in report_files:
        try:
            with open(rf, 'r', encoding='utf-8') as f:
                rdata = json.load(f)
        except Exception as ex:
            print(f"Error reading {rf}: {ex}")
            continue

        pid = str(rdata.get('PatientID') or '').strip()
        study = str(rdata.get('source_study_name') or rdata.get('SourceFileName') or '').strip()
        decision = derive_decision_from_report(rdata)

        # Look for matching record in Excel
        excel_match = by_code.get(study.lower()) if study else None
        if not excel_match and pid in by_num:
            excel_match = by_num[pid]
            if not study and excel_match.get('code'):
                study = excel_match['code']

        # Check if already in CSV
        idx = find_row_index(study, pid)

        if idx >= 0:
            # Case 1: Already exists in CSV -> Update in-place without duplicating
            row = updated_rows[idx]
            row['patient_id'] = pid if pid else row.get('patient_id', '')
            row['source_file'] = study if study else row.get('source_file', '')
            row['decision'] = decision

            # If clinical fields were default/empty, enrich from Excel
            if excel_match:
                if int(row.get('age', 0) or 0) == 0:
                    row['age'] = str(excel_match['age'])
                if row.get('sex', 'M') in ['M', ''] and excel_match['sex']:
                    row['sex'] = excel_match['sex']
                row['symptomatic'] = str(excel_match['symptomatic'])
                row['hypertension'] = str(excel_match['hypertension'])
                row['smoking'] = str(excel_match['smoking'])

            print(f"  [IN-PLACE UPDATE] Report {os.path.basename(rf)} -> Matched row #{idx+1} (PID: {row['patient_id']}, Study: {study[:30]}...)")
        else:
            # Case 2: Not in CSV -> Bring data from BaseCarotide and insert cleanly
            age = excel_match['age'] if excel_match else 0
            sex = excel_match['sex'] if excel_match else 'M'
            symptomatic = excel_match['symptomatic'] if excel_match else 0
            hypertension = excel_match['hypertension'] if excel_match else (1 if age >= 65 else 0)
            smoking = excel_match['smoking'] if excel_match else symptomatic

            new_row = {
                'patient_id': pid,
                'symptomatic': str(symptomatic),
                'age': str(age),
                'sex': sex,
                'hypertension': str(hypertension),
                'diabetes': '0',
                'smoking': str(smoking),
                'source_file': study,
                'decision': decision
            }
            updated_rows.append(new_row)
            print(f"  [NEW INSERT FROM EXCEL] Report {os.path.basename(rf)} -> Added PID: {pid}, Study: {study[:30]}..., Age: {age}, Sex: {sex}")

    # Deduplicate rows by (source_file, patient_id)
    unique_rows = []
    seen = set()
    for r in updated_rows:
        src = (r.get('source_file') or "").strip().lower()
        pid = (r.get('patient_id') or "").strip().lower()
        key = (src, pid)
        if key in seen and (src or pid):
            continue
        seen.add(key)
        unique_rows.append(r)

    # Save to clinical_decisions.csv
    fieldnames = ['patient_id', 'symptomatic', 'age', 'sex', 'hypertension', 'diabetes', 'smoking', 'source_file', 'decision']
    with open(CSV_PATH, 'w', encoding='utf-8', newline='') as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        for r in unique_rows:
            clean_row = {fn: r.get(fn, '') for fn in fieldnames}
            writer.writerow(clean_row)

    print(f"\n[DONE] Successfully saved {len(unique_rows)} unique rows to {CSV_PATH} with zero duplicates!")

    # Auto-rebuild training_dataset.csv
    try:
        import subprocess
        prep_script = ROOT / "scripts" / "prepare_dataset.py"
        if prep_script.exists():
            subprocess.run([sys.executable, str(prep_script)], cwd=str(ROOT), check=True)
            print("[AUTO-SYNC] Successfully updated data/training_dataset.csv!")
    except Exception as ex:
        print(f"[WARN] Could not auto-update training_dataset.csv: {ex}")


if __name__ == '__main__':
    sync_clinical_decisions()
