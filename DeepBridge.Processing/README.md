# DeepBridge.Processing — HUProcessor

Résumé des ajouts

- Nouveau projet/fichier : DeepBridge.Processing\HUProcessor.cs
- Classe : DeepBridge.Processing.HUProcessor

Fonctionnalités implémentées

1. Validation/Clamping HU
   - Lors de l'instanciation, le volume d'entrée (DicomVolume.VoxelData de type float[Z,Y,X]) est clampé dans la plage [-1024, 3071].

2. Filtrage anti‑bruit
   - Filtre médian 3D 3x3x3 (par défaut).
   - Option alternative : filtre gaussien 3x3x3 implémenté de façon séparables (X, Y, Z).

3. Extraction du masque vaisseaux
   - Propriété publique VesselMask (bool[Z,Y,X]) : true pour les voxels dont la valeur filtrée est dans [150, 350] HU.

4. Exposition des résultats
   - Propriétés publiques :
     - FilteredVolume (float[Z,Y,X]) — le volume après clamp + filtrage
     - VesselMask (bool[Z,Y,X]) — masque binaire des vaisseaux

5. ApplyVascularWindowing
   - Méthode publique : ApplyVascularWindowing(float[,,] volume = null)
   - Comportement :
     - Clippe entre -100 et +500 HU
     - Normalise chaque voxel en [0,1] via (HU - (-100)) / (500 - (-100))
     - Retourne un nouveau float[Z,Y,X] normalisé
     - Si `volume` est null, la méthode utilise `FilteredVolume`.

Compatibilité et remarque importante

- Le type DicomVolume provient du projet DeepBridge.Core (DeepBridge.Core.Models.DicomVolume).
- Actuellement DeepBridge.Core cible .NET Framework 4.7.2 tandis que DeepBridge.Processing cible .NET 10.0.
  - Un projet ciblant net10.0 NE PEUT PAS référencer un projet ciblant net472.
  - Pour utiliser DicomVolume directement depuis DeepBridge.Processing, il faut une des actions suivantes :
    1) Faire cibler DeepBridge.Processing sur une TFM compatible (ex. net472 ou net6/net7 si DeepBridge.Core est adapté),
    2) Rendre DeepBridge.Core compatible (ex. déplacer/adapter DicomVolume dans une bibliothèque netstandard2.0),
    3) Copier/dupliquer la définition DicomVolume dans DeepBridge.Processing (non recommandé pour maintenance).

Instructions d'utilisation rapide

- Exemple d'usage :

  1. Charger un volume via DeepBridge.Core.Services.DicomLoader.LoadFullVolume(...).
  2. Instancier :
     var proc = new DeepBridge.Processing.HUProcessor(volume, useMedian3D: true);
  3. Accéder aux résultats :
     - proc.FilteredVolume
     - proc.VesselMask
  4. Appliquer le vascular windowing (normalisé) :
     var normalized = proc.ApplyVascularWindowing();

Tests et validation

- Pour tester rapidement, créez un petit projet console ou un test unitaire qui :
  - Génère un volume synthétique (float[,,]) ou charge un petit dataset DICOM
  - Vérifie : clamp (min/max), présence/absence d'éléments dans VesselMask, valeurs normalisées entre 0 et 1

Prochaines options que je peux implémenter

- Rendre seuils et type de filtre paramétrables via constructeur/options
- Ajouter tests unitaires automatisés (MSTest/xUnit)
- Optimisations mémoire/perf (Span, buffers réutilisables, vectorisation)
- Déplacer DicomVolume dans une bibliothèque partagée netstandard pour résoudre la compatibilité

Si vous voulez que j'ajoute l'une de ces options ou que j'ajoute README en anglais, dites lequel.