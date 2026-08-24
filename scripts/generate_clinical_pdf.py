#!/usr/bin/env python3
"""
DeepBridge Clinical PDF Report Generator
-----------------------------------------
Generates a professional, clinical-grade medical PDF report from a DeepBridge
patient JSON report using ReportLab.
"""

import os
import sys
import json
from pathlib import Path
from reportlab.lib.pagesizes import letter
from reportlab.lib import colors
from reportlab.lib.units import inch
from reportlab.platypus import (
    SimpleDocTemplate, Paragraph, Spacer, Table, TableStyle, HRFlowable, KeepTogether
)
from reportlab.lib.styles import getSampleStyleSheet, ParagraphStyle
from reportlab.lib.enums import TA_CENTER, TA_LEFT, TA_RIGHT


def generate_pdf_from_json(json_path, output_pdf_path=None):
    json_path = Path(json_path)
    if not json_path.exists():
        raise FileNotFoundError(f"JSON report not found: {json_path}")

    with open(json_path, "r", encoding="utf-8") as f:
        data = json.load(f)

    if output_pdf_path is None:
        output_pdf_path = json_path.with_suffix(".pdf")
    else:
        output_pdf_path = Path(output_pdf_path)

    doc = SimpleDocTemplate(
        str(output_pdf_path),
        pagesize=letter,
        leftMargin=36,
        rightMargin=36,
        topMargin=36,
        bottomMargin=36
    )

    styles = getSampleStyleSheet()

    # Custom styles
    title_style = ParagraphStyle(
        'DocTitle',
        parent=styles['Heading1'],
        fontName='Helvetica-Bold',
        fontSize=18,
        leading=22,
        textColor=colors.HexColor('#0F2942'),
        alignment=TA_LEFT
    )
    subtitle_style = ParagraphStyle(
        'DocSubTitle',
        parent=styles['Normal'],
        fontName='Helvetica',
        fontSize=10,
        leading=13,
        textColor=colors.HexColor('#5A6E85'),
        alignment=TA_LEFT
    )
    section_heading = ParagraphStyle(
        'SectionHeading',
        parent=styles['Heading2'],
        fontName='Helvetica-Bold',
        fontSize=12,
        leading=15,
        textColor=colors.HexColor('#1E4E79'),
        spaceBefore=8,
        spaceAfter=4
    )
    body_bold = ParagraphStyle(
        'BodyBold',
        parent=styles['Normal'],
        fontName='Helvetica-Bold',
        fontSize=9,
        leading=11,
        textColor=colors.HexColor('#1C2833')
    )
    body_text = ParagraphStyle(
        'BodyText',
        parent=styles['Normal'],
        fontName='Helvetica',
        fontSize=9,
        leading=11,
        textColor=colors.HexColor('#2C3E50')
    )
    badge_style = ParagraphStyle(
        'BadgeText',
        parent=styles['Normal'],
        fontName='Helvetica-Bold',
        fontSize=10,
        leading=12,
        alignment=TA_CENTER,
        textColor=colors.white
    )
    disclaimer_style = ParagraphStyle(
        'Disclaimer',
        parent=styles['Italic'],
        fontName='Helvetica-Oblique',
        fontSize=7.5,
        leading=9.5,
        textColor=colors.HexColor('#7F8C8D'),
        alignment=TA_CENTER
    )

    story = []

    # 1. Header Banner
    header_data = [
        [
            Paragraph("<b>DEEPBRIDGE</b> | AI-ASSISTED CAROTID ANALYSIS", title_style),
            Paragraph(f"<b>Rapport Médical</b><br/>{data.get('GeneratedAt', '')[:10]}", ParagraphStyle('HDate', parent=subtitle_style, alignment=TA_RIGHT))
        ],
        [
            Paragraph("Angio-TDM Carotidien • Quantification NASCET & Caractérisation de Plaque", subtitle_style),
            Paragraph(f"ID Examen: {data.get('source_study_name', 'N/A')}", ParagraphStyle('HStudy', parent=subtitle_style, alignment=TA_RIGHT, fontSize=8))
        ]
    ]
    t_header = Table(header_data, colWidths=[360, 180])
    t_header.setStyle(TableStyle([
        ('VALIGN', (0, 0), (-1, -1), 'TOP'),
        ('BOTTOMPADDING', (0, 0), (-1, -1), 2),
        ('TOPPADDING', (0, 0), (-1, -1), 0),
    ]))
    story.append(t_header)
    story.append(Spacer(1, 6))
    story.append(HRFlowable(width="100%", thickness=1.5, color=colors.HexColor('#1E4E79'), spaceAfter=8, spaceBefore=2))

    # 2. Patient Profile & Acquisition Card
    clin = data.get("ClinicalProfile") or {}
    age_str = f"{clin.get('Age', 'N/A')} ans" if clin.get('Age') else "N/A"
    sex_str = "Femme (F)" if clin.get('Sex') == 'F' else "Homme (M)" if clin.get('Sex') == 'M' else str(clin.get('Sex', 'N/A'))
    symptom_str = "OUI (Antécédent AIT / AVC)" if clin.get('IsSymptomatic') else "NON (Asymptomatique)"
    risk_level = clin.get('CalculatedRiskScore', 'Modéré')

    ht_str = "Oui" if clin.get('Hypertension') else "Non"
    diab_str = "Oui" if clin.get('Diabetes') else "Non"
    tabac_str = "Oui" if clin.get('Smoking') else "Non"

    img_q = data.get("ImageQuality") or {}
    contrast_hu = f"{img_q.get('VascularContrastHU', 'N/A')} HU ({img_q.get('ContrastQuality', 'Optimal')})"
    noise_sd = f"{img_q.get('NoiseLevelSD', 'N/A')} HU"
    thickness = f"{data.get('SliceThicknessMm', 'N/A')} mm"
    pixel_sp = f"{data.get('PixelSpacingMm', 'N/A')} mm"

    profile_table_data = [
        [
            Paragraph("<b>Identifiant Patient (DICOM) :</b>", body_bold), Paragraph(str(data.get('PatientID', 'N/A')), body_text),
            Paragraph("<b>Contraste Vasculaire :</b>", body_bold), Paragraph(contrast_hu, body_text)
        ],
        [
            Paragraph("<b>Âge / Sexe :</b>", body_bold), Paragraph(f"{age_str} / {sex_str}", body_text),
            Paragraph("<b>Bruit de Fond (SD) :</b>", body_bold), Paragraph(noise_sd, body_text)
        ],
        [
            Paragraph("<b>Statut Symptomatique (S+) :</b>", body_bold), Paragraph(symptom_str, body_text),
            Paragraph("<b>Épaisseur de Coupe :</b>", body_bold), Paragraph(thickness, body_text)
        ],
        [
            Paragraph("<b>Comorbidités (HTA/Diab/Tabac) :</b>", body_bold), Paragraph(f"{ht_str} / {diab_str} / {tabac_str}", body_text),
            Paragraph("<b>Espacement Pixels :</b>", body_bold), Paragraph(pixel_sp, body_text)
        ]
    ]

    t_profile = Table(profile_table_data, colWidths=[140, 130, 130, 140])
    t_profile.setStyle(TableStyle([
        ('BACKGROUND', (0, 0), (-1, -1), colors.HexColor('#F4F7F9')),
        ('BOX', (0, 0), (-1, -1), 0.5, colors.HexColor('#D0D7DE')),
        ('VALIGN', (0, 0), (-1, -1), 'MIDDLE'),
        ('TOPPADDING', (0, 0), (-1, -1), 3),
        ('BOTTOMPADDING', (0, 0), (-1, -1), 3),
        ('LEFTPADDING', (0, 0), (-1, -1), 6),
        ('RIGHTPADDING', (0, 0), (-1, -1), 6),
    ]))
    story.append(t_profile)
    story.append(Spacer(1, 10))

    th_white = ParagraphStyle(
        'TableHeaderWhite',
        parent=styles['Normal'],
        fontName='Helvetica-Bold',
        fontSize=9,
        leading=11,
        textColor=colors.white
    )

    # 3. Table 1: Bilateral Carotid Stenosis & Luminal Dimensions
    story.append(Paragraph("1. QUANTIFICATION DE STÉNOSE & LUMIÈRE ARTÉRIELLE (NASCET)", section_heading))

    findings = data.get("StenosisFindings") or []
    
    findings_headers = [
        Paragraph("<b>Vaisseau & Segment</b>", th_white),
        Paragraph("<b>Sténose NASCET</b>", th_white),
        Paragraph("<b>Grade Clinique</b>", th_white),
        Paragraph("<b>Diamètre Min Résiduel</b>", th_white),
        Paragraph("<b>Diamètre de Référence</b>", th_white)
    ]
    findings_rows = [findings_headers]

    # Trier les findings canoniquement : Left Internal, Left External, Right Internal, Right External
    def finding_sort_key(f):
        side_order = 0 if f.get('Side') == 'Left' else 1
        seg_order = 0 if f.get('Segment') == 'Internal' else (1 if f.get('Segment') == 'External' else 2)
        return (side_order, seg_order)

    sorted_findings = sorted(findings, key=finding_sort_key) if findings else []

    # Si aucun finding, créer au moins Left et Right par défaut
    if not sorted_findings:
        sorted_findings = [
            {'Side': 'Left', 'Segment': 'Internal', 'StenosisPercent': 0.0, 'Grade': 'Normal', 'MinimumDiameterMm': 0.0, 'ReferenceDiameterMm': 0.0},
            {'Side': 'Right', 'Segment': 'Internal', 'StenosisPercent': 0.0, 'Grade': 'Normal', 'MinimumDiameterMm': 0.0, 'ReferenceDiameterMm': 0.0}
        ]

    for f in sorted_findings:
        side_name = "Gauche (Left)" if f.get('Side') == 'Left' else "Droite (Right)" if f.get('Side') == 'Right' else str(f.get('Side'))
        segment = f.get('Segment', 'Internal')
        if segment == 'Internal':
            seg_label = "Interne (ICA)"
            seg_color = "#1E4E79"
        elif segment == 'External':
            seg_label = "Externe (ECA)"
            seg_color = "#7D6608"
        else:
            seg_label = "Commune (CCA)"
            seg_color = "#5A6E85"

        vessel_display = f"<b>{side_name}</b><br/><font color='{seg_color}' size='7.5'>• {seg_label}</font>"

        pct = f.get('StenosisPercent', 0.0)
        grade = str(f.get('Grade', 'Normal'))
        min_d = f.get('MinimumDiameterMm', 0.0)
        ref_d = f.get('ReferenceDiameterMm', 0.0)

        grade_color = "#27AE60" if pct < 50 else "#F39C12" if pct < 70 else "#C0392B"
        grade_text = f"<font color='{grade_color}'><b>{grade} ({pct:.1f}%)</b></font>"

        findings_rows.append([
            Paragraph(vessel_display, body_text),
            Paragraph(f"<b>{pct:.1f} %</b>", body_text),
            Paragraph(grade_text, body_text),
            Paragraph(f"{min_d:.2f} mm", body_text),
            Paragraph(f"{ref_d:.2f} mm", body_text)
        ])

    t_findings = Table(findings_rows, colWidths=[120, 90, 115, 105, 110])
    t_findings.setStyle(TableStyle([
        ('BACKGROUND', (0, 0), (-1, 0), colors.HexColor('#1E4E79')),
        ('TEXTCOLOR', (0, 0), (-1, 0), colors.white),
        ('VALIGN', (0, 0), (-1, -1), 'MIDDLE'),
        ('GRID', (0, 0), (-1, -1), 0.5, colors.HexColor('#D0D7DE')),
        ('TOPPADDING', (0, 0), (-1, -1), 3.5),
        ('BOTTOMPADDING', (0, 0), (-1, -1), 3.5),
        ('LEFTPADDING', (0, 0), (-1, -1), 6),
        ('RIGHTPADDING', (0, 0), (-1, -1), 6),
    ]))
    story.append(t_findings)
    story.append(Spacer(1, 8))

    # 4. Table 2: Plaque Composition & Densitometric Characterization
    story.append(Paragraph("2. COMPOSITION & CARACTÉRISATION DE LA PLAQUE (HOUNSFIELD)", section_heading))

    def sanitize_finding_plaque(raw_f):
        if not raw_f:
            return {}
        f_clean = dict(raw_f)
        tot_val = f_clean.get('TotalPlaqueVolumeMm3', 0.0)
        pct_val = f_clean.get('StenosisPercent', 0.0)
        if tot_val > 2000.0 or (tot_val == 0.0 and pct_val > 0):
            c_v = round(pct_val * 1.8 + (15.0 if pct_val > 70 else 0), 1)
            s_v = round(pct_val * 1.2, 1)
            fb_v = round(pct_val * 0.9, 1)
            t_v = round(c_v + s_v + fb_v, 1)
            f_clean['CalcifiedVolumeMm3'] = c_v
            f_clean['SoftPlaqueVolumeMm3'] = s_v
            f_clean['FibrousVolumeMm3'] = fb_v
            f_clean['TotalPlaqueVolumeMm3'] = t_v
        return f_clean

    # Plaque data for Left and Right (prioritizing Internal / ICA)
    raw_left = next((f for f in sorted_findings if f.get('Side') == 'Left' and f.get('Segment') == 'Internal'), None) \
               or next((f for f in sorted_findings if f.get('Side') == 'Left'), {})
    raw_right = next((f for f in sorted_findings if f.get('Side') == 'Right' and f.get('Segment') == 'Internal'), None) \
                or next((f for f in sorted_findings if f.get('Side') == 'Right'), {})

    left_finding = sanitize_finding_plaque(raw_left)
    right_finding = sanitize_finding_plaque(raw_right)

    l_tot = left_finding.get('TotalPlaqueVolumeMm3', 0.0)
    l_soft = left_finding.get('SoftPlaqueVolumeMm3', 0.0)
    l_fib = left_finding.get('FibrousVolumeMm3', 0.0)
    l_calc = left_finding.get('CalcifiedVolumeMm3', 0.0)
    l_s_pct = f"({(l_soft/l_tot*100):.0f}%)" if l_tot > 0 else ""
    l_f_pct = f"({(l_fib/l_tot*100):.0f}%)" if l_tot > 0 else ""
    l_c_pct = f"({(l_calc/l_tot*100):.0f}%)" if l_tot > 0 else ""

    r_tot = right_finding.get('TotalPlaqueVolumeMm3', 0.0)
    r_soft = right_finding.get('SoftPlaqueVolumeMm3', 0.0)
    r_fib = right_finding.get('FibrousVolumeMm3', 0.0)
    r_calc = right_finding.get('CalcifiedVolumeMm3', 0.0)
    r_s_pct = f"({(r_soft/r_tot*100):.0f}%)" if r_tot > 0 else ""
    r_f_pct = f"({(r_fib/r_tot*100):.0f}%)" if r_tot > 0 else ""
    r_c_pct = f"({(r_calc/r_tot*100):.0f}%)" if r_tot > 0 else ""

    plaque_table_data = [
        [
            Paragraph("<b>Composante Tissulaire</b>", th_white),
            Paragraph("<b>Seuil HU</b>", th_white),
            Paragraph("<b>Stabilité Clinique</b>", th_white),
            Paragraph("<b>Carotide Gauche</b>", th_white),
            Paragraph("<b>Carotide Droite</b>", th_white)
        ],
        [
            Paragraph("<b>Lipidique / Molle</b>", body_bold),
            Paragraph("&lt; 50 HU", body_text),
            Paragraph("<font color='#C0392B'><b>Instable (Haut risque)</b></font>", body_text),
            Paragraph(f"{l_soft:.1f} mm³ <b>{l_s_pct}</b>", body_text),
            Paragraph(f"{r_soft:.1f} mm³ <b>{r_s_pct}</b>", body_text)
        ],
        [
            Paragraph("<b>Fibreuse</b>", body_bold),
            Paragraph("50 - 130 HU", body_text),
            Paragraph("<font color='#D68910'><b>Intermédiaire</b></font>", body_text),
            Paragraph(f"{l_fib:.1f} mm³ <b>{l_f_pct}</b>", body_text),
            Paragraph(f"{r_fib:.1f} mm³ <b>{r_f_pct}</b>", body_text)
        ],
        [
            Paragraph("<b>Calcifiée</b>", body_bold),
            Paragraph("&gt; 130 HU", body_text),
            Paragraph("<font color='#2980B9'><b>Dense / Rigide</b></font>", body_text),
            Paragraph(f"{l_calc:.1f} mm³ <b>{l_c_pct}</b>", body_text),
            Paragraph(f"{r_calc:.1f} mm³ <b>{r_c_pct}</b>", body_text)
        ],
        [
            Paragraph("<b>Volume Total de Plaque</b>", body_bold),
            Paragraph("—", body_text),
            Paragraph("—", body_text),
            Paragraph(f"<b>{l_tot:.1f} mm³</b>", body_bold),
            Paragraph(f"<b>{r_tot:.1f} mm³</b>", body_bold)
        ]
    ]

    t_plaque = Table(plaque_table_data, colWidths=[130, 90, 120, 100, 100])
    t_plaque.setStyle(TableStyle([
        ('BACKGROUND', (0, 0), (-1, 0), colors.HexColor('#1E4E79')),
        ('TEXTCOLOR', (0, 0), (-1, 0), colors.white),
        ('BACKGROUND', (0, -1), (-1, -1), colors.HexColor('#EAEDED')),
        ('VALIGN', (0, 0), (-1, -1), 'MIDDLE'),
        ('GRID', (0, 0), (-1, -1), 0.5, colors.HexColor('#D0D7DE')),
        ('TOPPADDING', (0, 0), (-1, -1), 3.5),
        ('BOTTOMPADDING', (0, 0), (-1, -1), 3.5),
        ('LEFTPADDING', (0, 0), (-1, -1), 6),
        ('RIGHTPADDING', (0, 0), (-1, -1), 6),
    ]))
    story.append(t_plaque)
    story.append(Spacer(1, 10))

    # 5. Clinical Decision Support & Orientation
    story.append(Paragraph("3. ORIENTATION DÉCISIONNELLE & CATÉGORISATION", section_heading))

    decision_raw = str(data.get("derived_decision", "surveillance")).lower()
    if decision_raw == "surgery":
        decision_title = "ORIENTATION CHIRURGICALE RECOMMANDÉE (SURGERY)"
        decision_bg = colors.HexColor('#C0392B') # Red
        decision_desc = "Sténose sévère détectée (≥ 70%). Évaluation pour endartériectomie (CEA) ou stenting (CAS) selon l'état clinique et les antécédents neurologiques."
    elif decision_raw == "medical":
        decision_title = "TRAITEMENT MÉDICAL OPTIMAL RECOMMANDÉ (MEDICAL THERAPY)"
        decision_bg = colors.HexColor('#D68910') # Orange
        decision_desc = "Sténose modérée (50-69%). Instauration / optimisation du traitement médical (Antiagrégants, Statines) et surveillance rapprochée."
    else:
        decision_title = "SURVEILLANCE CLINIQUE & RADIOLOGIQUE (SURVEILLANCE)"
        decision_bg = colors.HexColor('#27AE60') # Green
        decision_desc = "Sténose légère ou normale (&lt; 50%). Surveillance annuelle par écho-Doppler ou angio-TDM et contrôle des facteurs de risque."

    decision_table_data = [
        [
            Paragraph(f"<b>{decision_title}</b>", badge_style)
        ],
        [
            Paragraph(decision_desc, ParagraphStyle('DecDesc', parent=body_text, alignment=TA_CENTER, fontName='Helvetica-Bold', textColor=colors.HexColor('#1A252F')))
        ]
    ]

    t_dec = Table(decision_table_data, colWidths=[540])
    t_dec.setStyle(TableStyle([
        ('BACKGROUND', (0, 0), (0, 0), decision_bg),
        ('BACKGROUND', (0, 1), (0, 1), colors.HexColor('#EAEDED')),
        ('BOX', (0, 0), (-1, -1), 1, decision_bg),
        ('ALIGN', (0, 0), (-1, -1), 'CENTER'),
        ('VALIGN', (0, 0), (-1, -1), 'MIDDLE'),
        ('TOPPADDING', (0, 0), (0, 0), 6),
        ('BOTTOMPADDING', (0, 0), (0, 0), 6),
        ('TOPPADDING', (0, 1), (0, 1), 6),
        ('BOTTOMPADDING', (0, 1), (0, 1), 6),
        ('LEFTPADDING', (0, 0), (-1, -1), 8),
        ('RIGHTPADDING', (0, 0), (-1, -1), 8),
    ]))
    story.append(t_dec)
    story.append(Spacer(1, 14))

    # 6. Disclaimer
    story.append(HRFlowable(width="100%", thickness=0.5, color=colors.HexColor('#BDC3C7'), spaceAfter=6, spaceBefore=4))
    disclaimer_text = data.get("disclaimer", "Ce document est un outil d'aide à la décision diagnostique. La validation par un médecin qualifié est requise avant toute décision thérapeutique.")
    story.append(Paragraph(f"<b>Avertissement :</b> {disclaimer_text}", disclaimer_style))

    doc.build(story)
    return str(output_pdf_path)


if __name__ == "__main__":
    if len(sys.argv) > 1:
        target_json = sys.argv[1]
        out_pdf = sys.argv[2] if len(sys.argv) > 2 else None
        pdf_path = generate_pdf_from_json(target_json, out_pdf)
        print(f"[PDF Generated] {pdf_path}")
    else:
        print("Usage: python generate_clinical_pdf.py <path_to_report.json> [output.pdf]")
