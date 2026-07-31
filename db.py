"""
Local project database for the carotid labeler.

A single SQLite file (carotid.db, stdlib only — no extra dependency) keeps the
history of every study you open: its DICOM location + geometry (raw metadata),
the current annotation mask (compressed), and a log of saves. This is what lets
you reopen a previous patient to continue, extract its mask, or start a new one.

Tables
    projects     one row per DICOM series (identity = resolved dicom_dir)
    annotations  current mask blob + per-label voxel counts, one row per project
    save_log     append-only trail of save/open/export events
"""

import sqlite3
import io
import os
import json
import threading
import datetime

import numpy as np

DB_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "carotid.db")
_lock = threading.Lock()

_SCHEMA = """
CREATE TABLE IF NOT EXISTS projects (
    id            INTEGER PRIMARY KEY AUTOINCREMENT,
    patient_id    TEXT,
    dicom_dir     TEXT UNIQUE,
    series_uid    TEXT,
    nz INTEGER, ny INTEGER, nx INTEGER,
    spacing       TEXT,
    dcm_count     INTEGER,
    window_center INTEGER,
    window_width  INTEGER,
    note          TEXT,
    created_at    TEXT,
    updated_at    TEXT,
    last_opened   TEXT
);
CREATE TABLE IF NOT EXISTS annotations (
    project_id      INTEGER PRIMARY KEY REFERENCES projects(id) ON DELETE CASCADE,
    mask_npz        BLOB,
    labeled_voxels  TEXT,
    updated_at      TEXT
);
CREATE TABLE IF NOT EXISTS save_log (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    project_id      INTEGER REFERENCES projects(id) ON DELETE CASCADE,
    ts              TEXT,
    action          TEXT,
    labeled_voxels  TEXT
);
"""


def _conn():
    c = sqlite3.connect(DB_PATH)
    c.execute("PRAGMA journal_mode=WAL")
    c.execute("PRAGMA foreign_keys=ON")
    c.row_factory = sqlite3.Row
    return c


def _now():
    return datetime.datetime.now().isoformat(timespec="seconds")


def init_db():
    with _lock, _conn() as c:
        c.executescript(_SCHEMA)


def upsert_project(dicom_dir, meta):
    """Insert or update the project row for a DICOM folder. Returns its id."""
    now = _now()
    with _lock, _conn() as c:
        row = c.execute("SELECT id FROM projects WHERE dicom_dir=?", (dicom_dir,)).fetchone()
        vals = (
            meta["patient_id"], meta.get("series_uid", ""),
            meta["nz"], meta["ny"], meta["nx"], json.dumps(meta["spacing"]),
            meta["dcm_count"], meta["window_center"], meta["window_width"],
        )
        if row:
            pid = row["id"]
            c.execute(
                "UPDATE projects SET patient_id=?,series_uid=?,nz=?,ny=?,nx=?,spacing=?,"
                "dcm_count=?,window_center=?,window_width=?,last_opened=?,updated_at=? WHERE id=?",
                (*vals, now, now, pid),
            )
        else:
            cur = c.execute(
                "INSERT INTO projects(patient_id,series_uid,nz,ny,nx,spacing,dcm_count,"
                "window_center,window_width,dicom_dir,created_at,updated_at,last_opened) "
                "VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)",
                (*vals, dicom_dir, now, now, now),
            )
            pid = cur.lastrowid
        return pid


def get_project(pid):
    with _lock, _conn() as c:
        r = c.execute("SELECT * FROM projects WHERE id=?", (pid,)).fetchone()
        return dict(r) if r else None


def list_projects():
    with _lock, _conn() as c:
        rows = c.execute(
            "SELECT p.*, a.labeled_voxels AS av, a.updated_at AS saved_at "
            "FROM projects p LEFT JOIN annotations a ON a.project_id=p.id "
            "ORDER BY p.last_opened DESC"
        ).fetchall()
    out = []
    for r in rows:
        d = dict(r)
        try:
            d["spacing"] = json.loads(d.get("spacing") or "[]")
        except Exception:
            d["spacing"] = []
        try:
            d["labeled_voxels"] = json.loads(d.pop("av") or "{}")
        except Exception:
            d["labeled_voxels"] = {}
        out.append(d)
    return out


def save_annotation(pid, mask, voxel_counts, action="save"):
    """Store the current mask (compressed) + log the event."""
    buf = io.BytesIO()
    np.savez_compressed(buf, mask=mask)
    blob = buf.getvalue()
    now = _now()
    vox = json.dumps(voxel_counts)
    with _lock, _conn() as c:
        c.execute(
            "INSERT INTO annotations(project_id,mask_npz,labeled_voxels,updated_at) VALUES(?,?,?,?) "
            "ON CONFLICT(project_id) DO UPDATE SET mask_npz=excluded.mask_npz,"
            "labeled_voxels=excluded.labeled_voxels,updated_at=excluded.updated_at",
            (pid, blob, vox, now),
        )
        c.execute("INSERT INTO save_log(project_id,ts,action,labeled_voxels) VALUES(?,?,?,?)",
                  (pid, now, action, vox))


def load_annotation(pid, expected_shape):
    """Return the stored mask if present and its shape matches, else None."""
    with _lock, _conn() as c:
        r = c.execute("SELECT mask_npz FROM annotations WHERE project_id=?", (pid,)).fetchone()
    if not r or r["mask_npz"] is None:
        return None
    try:
        m = np.load(io.BytesIO(r["mask_npz"]))["mask"]
    except Exception:
        return None
    return m if tuple(m.shape) == tuple(expected_shape) else None


def log(pid, action, voxel_counts):
    with _lock, _conn() as c:
        c.execute("INSERT INTO save_log(project_id,ts,action,labeled_voxels) VALUES(?,?,?,?)",
                  (pid, _now(), action, json.dumps(voxel_counts)))


def delete_project(pid):
    with _lock, _conn() as c:
        c.execute("DELETE FROM projects WHERE id=?", (pid,))


def health():
    """Status + structure + counts for the landing-page database panel."""
    info = {
        "path": DB_PATH,
        "exists": os.path.exists(DB_PATH),
        "connected": False,
        "size_bytes": os.path.getsize(DB_PATH) if os.path.exists(DB_PATH) else 0,
        "sqlite_version": sqlite3.sqlite_version,
        "journal_mode": None,
        "tables": [],
        "totals": {},
    }
    try:
        with _lock, _conn() as c:
            info["connected"] = True
            info["journal_mode"] = c.execute("PRAGMA journal_mode").fetchone()[0]
            names = [r["name"] for r in c.execute(
                "SELECT name FROM sqlite_master WHERE type='table' "
                "AND name NOT LIKE 'sqlite_%' ORDER BY name")]
            for t in names:
                cols = [{"name": r["name"], "type": r["type"] or "", "pk": bool(r["pk"])}
                        for r in c.execute(f"PRAGMA table_info({t})")]
                n = c.execute(f"SELECT COUNT(*) AS n FROM {t}").fetchone()["n"]
                info["tables"].append({"name": t, "rows": n, "columns": cols})
            total_vox = 0
            for r in c.execute("SELECT labeled_voxels FROM annotations"):
                try:
                    total_vox += sum(int(v) for v in json.loads(r["labeled_voxels"] or "{}").values())
                except Exception:
                    pass
            info["totals"] = {
                "projects": c.execute("SELECT COUNT(*) AS n FROM projects").fetchone()["n"],
                "annotations": c.execute("SELECT COUNT(*) AS n FROM annotations").fetchone()["n"],
                "events": c.execute("SELECT COUNT(*) AS n FROM save_log").fetchone()["n"],
                "labeled_voxels": total_vox,
                "last_activity": c.execute("SELECT MAX(ts) AS t FROM save_log").fetchone()["t"],
            }
    except Exception as e:
        info["error"] = str(e)
    return info


def sample(table, limit=8):
    """Return a few rows of a table for the data browser. The mask blob is never
    returned raw — only its byte size."""
    allowed = {"projects", "annotations", "save_log"}
    if table not in allowed:
        return {"error": "unknown table", "rows": []}
    limit = max(1, min(50, int(limit)))
    with _lock, _conn() as c:
        if table == "annotations":
            q = ("SELECT project_id, labeled_voxels, updated_at, "
                 "LENGTH(mask_npz) AS mask_bytes FROM annotations "
                 "ORDER BY updated_at DESC LIMIT ?")
        elif table == "save_log":
            q = ("SELECT id, project_id, ts, action, labeled_voxels "
                 "FROM save_log ORDER BY id DESC LIMIT ?")
        else:
            q = ("SELECT id, patient_id, dicom_dir, series_uid, nz, ny, nx, "
                 "spacing, dcm_count, window_center, window_width, created_at, "
                 "last_opened FROM projects ORDER BY last_opened DESC LIMIT ?")
        rows = [dict(r) for r in c.execute(q, (limit,)).fetchall()]
    return {"table": table, "rows": rows}
