

import csv
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EXCEL_PATH = ROOT / "data" / "BaseCarotideAnonymisée.xlsx"
CSV_PATH = ROOT / "data" / "clinical_decisions.csv"

def read_excel_rows(excel_path, limit=50):
    with zipfile.ZipFile(excel_path, 'r') as z:
        shared_strings = []
        if 'xl/sharedStrings.xml' in z.namelist():
            tree = ET.fromstring(z.read('xl/sharedStrings.xml'))
            for si in tree.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}si'):
                t = si.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t')
                if t is not None and t.text is not None:
                    shared_strings.append(t.text)
                else:
                    r_texts = [r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t').text for r in si.findall('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}r') if r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t') is not None and r.find('{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t').text]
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

    header_row = parsed_rows[0]
    col_map = {col: header_row.get(col, '') for col in sorted(header_row.keys())}
    
    excel_records = []
    for r in parsed_rows[1:]:
        rec = {col_map.get(col, col): val for col, val in r.items()}
        if any(v.strip() for v in rec.values() if isinstance(v, str)):
            excel_records.append(rec)
            if len(excel_records) >= limit:
                break
    return excel_records

def parse_int(val, default=0):
    if not val:
        return default
    try:
        return int(float(str(val).strip()))
    except (ValueError, TypeError):
        return default

def parse_bool(val, default=0):
    if not val:
        return default
    s = str(val).strip().lower()
    if s in {'1', 'true', 'oui', 'yes'}:
        return 1
    if s in {'0', 'false', 'non', 'no', 'x'}:
        return 0
    try:
        return 1 if float(s) > 0 else 0
    except (ValueError, TypeError):
        return default

def merge_and_save(target_excel_count=50):
    # 1. Read existing rows from reports (Pt4, Pt2, Pt3, etc.)
    existing_reports = [
        {"patient_id": "1351653614", "symptomatic": 0, "age": 0, "sex": "M", "hypertension": 0, "diabetes": 0, "smoking": 0, "source_file": "Pt4", "decision": "surgery"},
        {"patient_id": "1358863719", "symptomatic": 0, "age": 0, "sex": "M", "hypertension": 0, "diabetes": 0, "smoking": 0, "source_file": "Pt2", "decision": "surgery"},
        {"patient_id": "1359723314", "symptomatic": 0, "age": 0, "sex": "M", "hypertension": 0, "diabetes": 0, "smoking": 0, "source_file": "Pt3", "decision": "surgery"},
    ]

    # 2. Read 50 rows from BaseCarotide
    excel_data = read_excel_rows(EXCEL_PATH, limit=target_excel_count)
    
    merged_rows = []
    seen_ids = set()

    for r in existing_reports:
        pid = r['patient_id']
        seen_ids.add(pid)
        merged_rows.append(r)

    for idx, row in enumerate(excel_data, start=1):
        raw_num = row.get('Numro') or row.get('Numéro') or row.get('Ordre tout') or ''
        pid = str(raw_num).strip()
        if not pid or pid == 'None':
            pid = str(idx)
        
        if pid in seen_ids:
            pid = f"{pid}_{idx}"
        seen_ids.add(pid)

        sex_raw = str(row.get('femme/homme', '0')).strip()
        sex = 'F' if sex_raw == '1' else 'M'
        age = parse_int(row.get('Age arrondi') or row.get('Age calcul', 0))
        symptomatic = 1 if (parse_bool(row.get('AIT/AVC')) == 1 or parse_bool(row.get('cplction N (stroke + periph)')) == 1) else 0
        smoking = parse_bool(row.get('S+'))
        hypertension = parse_bool(row.get('Arterio'))
        diabetes = 0
        code = str(row.get('CODES', '')).strip()
        decision = 'surgery'
        
        merged_rows.append({
            'patient_id': pid,
            'symptomatic': symptomatic,
            'age': age,
            'sex': sex,
            'hypertension': hypertension,
            'diabetes': diabetes,
            'smoking': smoking,
            'source_file': code,
            'decision': decision
        })

    fieldnames = ['patient_id', 'symptomatic', 'age', 'sex', 'hypertension', 'diabetes', 'smoking', 'source_file', 'decision']
    with CSV_PATH.open('w', newline='', encoding='utf-8') as f:
        writer = csv.DictWriter(f, fieldnames=fieldnames)
        writer.writeheader()
        for r in merged_rows:
            writer.writerow(r)

    print(f"Successfully wrote {len(merged_rows)} rows to {CSV_PATH}")

if __name__ == '__main__':
    merge_and_save(target_excel_count=50)
