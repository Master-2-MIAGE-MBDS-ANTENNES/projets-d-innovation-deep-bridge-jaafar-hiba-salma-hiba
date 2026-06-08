# 🦴 DeepBridge - Core Data Engine & Processing

## 📋 Présentation

Ce module est la porte d'entrée du projet **DeepBridge**. Il transforme des dossiers de fichiers DICOM bruts en un volume numérique structuré et nettoyé. Ensuite, son module de traitement avancé (`DeepBridge.Processing`) effectue diverses tâches de filtrage (Gaussien séparable, Médian 3D) et d'extraction de caractéristiques vasculaires comme le filtre de **Frangi**.

---

## 🛠 Travaux Réalisés Récemment

### 1. Harmonisation de l'Architecture (.NET 9)
- **Problème résolu :** `DeepBridge.Core` et `DeepBridge.Processing` ciblaient l'ancien `.NET Framework 4.7.2` (avec un vieux format `csproj`), créant des conflits avec l'application UI WPF qui cible `.NET 9.0-windows`.
- **Action apportée :** Tous les projets de la solution ciblent désormais **`net9.0-windows`** (format SDK-style), éliminant les incompatibilités et optimisant les performances. `Newtonsoft.Json`, `fo-dicom` et `MathNet.Numerics` ont été harmonisés.
- **Nettoyage :** Suppression de la duplication `AssemblyInfo.cs` qui causait l'erreur `CS0579`.

### 2. Intégration du Filtre de Frangi (Vesselness)
Le filtre de Frangi a été intégralement implémenté depuis zéro (sans dépendances lourdes pour les calculs propres) et intégré au pipeline de traitement pour extraire spécifiquement le réseau vasculaire (les carotides).

**Composants du Filtre (`DeepBridge.Core/Vesselness/`) :**
1. **`FrangiParameters.cs`** : Définition des constantes ($\alpha, \beta, C$) et de l'intervalle d'échelles $\sigma$. Preset "ForCarotids" et "FastDebug" inclus.
2. **`GaussianKernel.cs`** : Lissage Gaussien 3D séparable optimisé (3 passes 1D) accélérant considérablement le lissage avant calcul des dérivées.
3. **`HessianComputer.cs`** : Calcul par différences finies des 6 composantes de la matrice Hessienne, normalisées intrinsèquement par $\sigma^2$ (échelle spatiale de Lindeberg).
4. **`EigenSolver3x3.cs`** : Implémentation de la méthode analytique de Cardano pour décomposer la matrice Hessienne $3\times3$ et obtenir les valeurs propres $\lambda_1, \lambda_2, \lambda_3$ très rapidement.
5. **`FrangiFilter.cs`** : L'orchestrateur. Il gère la boucle multiscale et agrège le "Vesselness Score" via la formule originale de Frangi.

**Pipeline (`DeepBridge.Processing/VesselnessProcessor.cs`) :**
S'insère après le windowing (`HUProcessor`) pour obtenir un masque binaire final des vaisseaux hautement qualitatif. A été branché sur l'UI avec retour visuel !

### 3. Couverture de Tests unitaires (MSTest)
Création d'un projet de tests `DeepBridge.Tests` et de la suite `FrangiFilterTests.cs` (7 cas de tests validant la détection de structures tubulaires virtuelles, gérant l'absence de NaN et contenant les scores d'arrière-plan bas).

---

## 🛠 Spécifications Techniques

### Structure du Volume (`DicomVolume`)
* **Format :** Tableau 3D `float[Z, Y, X]`.
* **Unité :** Valeurs converties en **Unités Hounsfield (HU)**.
* **Calcul HU :** $HU = (PixelValue \times RescaleSlope) + RescaleIntercept$.
* **Orientation :** Tranches triées physiquement selon l'axe **Z**.

### Géométrie et Métadonnées
Utiliser exclusivement les propriétés de `scan_report.json` :
| Propriété | Valeur type | Description |
| --- | --- | --- |
| `PixelSpacing` | 0.488 mm | Taille d'un pixel en X et Y. |
| `SliceThickness` | **5.62 mm** | Espacement réel calculé (Z-gap). |
| `NominalThickness` | 3.00 mm | Épaisseur d'acquisition. |

---

## ✅ Rapport de Qualité (QA)

* **Filtrage des "Scouts" :** Les images de repérage (Topogrammes) sont automatiquement exclues.
* **Détection des Trous (Gaps) :** Si `Status` est "Problème", vérifier les `Errors` (ex: trou de 49.44 mm, alerte un décalage ou coupe manquante).
* **Cohérence du Spacing :** Alerte sur les incohérences d'épaisseur entre les DICOM.
