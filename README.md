# Carotid Labeler

Outil de labellisation semi-automatique rapide pour les artères carotides
cervicales et cérébrales sur angioscanner (CT angiography), produisant des
masques prêts pour nnU-Net. Construit autour d'une idée simple : la lumière
opacifiée par le contraste est brillante, donc un seul clic peut faire croître
un vaisseau sur des centaines de coupes au lieu de peindre chacune à la main.

## Pourquoi c'est rapide

Peindre à la main un CTA cervical de 1000 coupes prend environ une journée par
patient. Ici, le flux de travail est :

1. Cliquer une fois à l'intérieur de la lumière carotidienne au niveau du cou.
2. Une croissance de région 3D remonte le vaisseau brillant coupe par coupe et
   s'arrête à l'os.
3. L'annotateur corrige seulement les 10 % difficiles (le siphon à la base du
   crâne, où l'os et le contraste ont une densité similaire).
4. Exporter un masque NIfTI dont la géométrie correspond exactement au CT.

Validé sur une étude TSA réelle de 1059 coupes : une seule graine (seed) a fait
croître un masque carotidien propre sur 240 coupes sans fuite dans l'os.

## Labels

| valeur | nom   | signification            |
|--------|-------|--------------------------|
| 1      | R-CCA | carotide commune droite  |
| 2      | L-CCA | carotide commune gauche  |
| 3      | R-ICA | carotide interne droite  |
| 4      | L-ICA | carotide interne gauche  |

Règle d'inversion latérale du protocole : la DROITE du patient est à GAUCHE de
l'écran. La visionneuse affiche ce rappel sur chaque coupe.

## Exécution en local

```bash
cd backend
pip install -r ../requirements.txt
uvicorn app:app --reload --port 8000
```

Ouvrir http://localhost:8000, coller le chemin d'un dossier DICOM (le dossier
contenant les fichiers .dcm d'une série), cliquer sur Charger la série.

## Contrôles

| action                  | comment                                |
|-------------------------|-----------------------------------------|
| défiler les coupes      | molette de la souris, ou flèches haut/bas |
| choisir un label        | cliquer sur le label, ou touches 1 à 4  |
| croissance par graine   | mode Graine, cliquer dans le vaisseau   |
| correction manuelle     | mode Pinceau, glisser                   |
| effacer                 | mode Gomme, glisser                     |
| fenêtre / contraste     | curseurs centre et largeur              |
| exporter                | .nii.gz multi-label ou binaire          |

## Ajuster la croissance

La croissance conserve les voxels dans une bande de Hounsfield (HU), par
défaut 150 à 450. La lumière opacifiée se situe dans cette bande, l'os est plus
dense et est exclu. Si un vaisseau peu contrasté est manqué, augmenter
légèrement la borne supérieure. Si la croissance déborde dans l'os, la graine a
été placée trop près de l'os ou la borne supérieure est trop élevée.

Pour la carotide interne à la base du crâne (la virgule / siphon à l'intérieur
du rocher pétreux), le seuillage seul n'est pas fiable. Utiliser le pinceau à
cet endroit, ou ajouter un préfiltre de vesselness de Frangi (voir feuille de
route).

## Transmission vers nnU-Net

```
nnUNet_raw/Dataset001_Carotid/
  imagesTr/patient001_0000.nii.gz   <- convertir la série CT une fois avec SimpleITK
  labelsTr/patient001.nii.gz        <- l'export de cet outil
```

Les deux fichiers proviennent de SimpleITK avec un espacement (spacing), une
origine et une direction identiques, donc ils s'alignent voxel par voxel.

## Feuille de route : usage interne aujourd'hui, SaaS ensuite

Cet outil tourne aujourd'hui sur une seule machine. Le chemin vers un produit
commercialisable conserve le même moteur et le même backend :

Phase 1 (cette version) : un seul utilisateur, en local, une étude à la fois,
export de fichiers.

Phase 2 (meilleurs masques) : ajouter un filtre de vesselness de Frangi et une
croissance guidée par ligne centrale (centerline) pour que l'ICA à la base du
crâne nécessite presque aucun nettoyage manuel. C'est l'avantage qualité
différenciant.

Phase 3 (multi-utilisateurs) : ajouter une authentification, une table
Postgres pour les études et annotations, une piste d'audit par annotateur, et
l'étape de revue qualité du document (l'annotateur soumet, le relecteur
approuve ou rejette). Le backend FastAPI reste, on ajoute l'authentification et
une base de données.

Phase 4 (SaaS) : stockage objet pour les études, facturation par siège, un
modèle projet / dataset pour que chaque client labellise ses propres données.
Déployer le même conteneur derrière un répartiteur de charge (load balancer).

Rien de la phase 1 n'est jeté. Le moteur de croissance par graine dans
engine.py est la partie pour laquelle les clients paient.
