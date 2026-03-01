

# 🦴 DeepBridge - Core Data Engine (Module A)

## 📋 Présentation

Ce module est la porte d'entrée du projet **DeepBridge**. Il transforme des dossiers de fichiers DICOM bruts (provenant du CHU de Nice) en un volume numérique structuré et nettoyé pour les étapes de segmentation et de visualisation 3D.

---

## 🛠 Spécifications Techniques (Pour Personne B)

### 1. Structure du Volume

Le volume est exposé via la classe `DicomVolume` avec les caractéristiques suivantes :

* **Format :** Tableau 3D de type `float[Z, Y, X]`.
* **Unité :** Les valeurs sont déjà converties en **Unités Hounsfield (HU)**.
* **Calcul HU :** Appliqué via la formule $HU = (PixelValue \times RescaleSlope) + RescaleIntercept$.
* **Orientation :** Les tranches sont triées physiquement selon l'axe **Z** (`ImagePositionPatient`).

### 2. Géométrie et Métadonnées (Tâche 1.3 & 1.4)

Pour tes calculs de distances ou de volumes, utilise **exclusivement** les propriétés suivantes présentes dans le fichier `scan_report.json` :

| Propriété | Valeur type | Description |
| --- | --- | --- |
| `PixelSpacing` | 0.488 mm | Taille d'un pixel en X et Y. |
| `SliceThickness` | **5.62 mm** | **IMPORTANT :** C'est l'espacement réel (Z-gap) calculé entre les coupes. |
| `NominalThickness` | 3.00 mm | Épaisseur d'acquisition (info médicale uniquement). |
| `RescaleSlope` | 1.0 | Pente de conversion HU. |
| `RescaleIntercept` | -1024.0 | Décalage de conversion HU. |

---

## ✅ Rapport de Qualité (QA) - Tâche 1.5

Chaque patient génère un rapport de diagnostic. Voici comment interpréter les alertes que j'ai mises en place :

* **Filtrage des "Scouts" :** Les images de repérage (Topogrammes/Localizers) sont automatiquement détectées et **exclues** du volume pour ne pas polluer la reconstruction 3D.
* **Détection des Trous (Gaps) :** * Si le `Status` est **"Problème"**, vérifie la liste `Errors`.
* *Exemple :* Un trou de **49.44 mm** détecté signifie qu'il manque environ 8 à 9 tranches dans la série ou bien il s'agit d'une coupe latéral. La visualisation 3D présentera un "saut" visuel à cet endroit.


* **Cohérence du Spacing :** Le système alerte si l'écart physique entre les tranches s'éloigne de l'épaisseur déclarée par le scanner.

---


## ⚠️ Notes sur les Dépendances

* **FellowOakDicom (fo-dicom) :** Utilisé pour le parsing bas niveau.
* **HelixToolkit :** Si tu vois un warning de restauration NuGet, mets à jour le package vers la dernière version stable de `.NET Core`.
