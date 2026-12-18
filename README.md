# Pourquoi ça lag

Logiciel Windows qui identifie ce qui provoque les lags en jeu (CPU, GPU, jeu, chaleur, disque, RAM, pilotes).

**Télécharger** : `PourquoiCaLag.exe` dans la [dernière release](../../releases/latest). Windows 10/11 64 bits, droits administrateur.


`PourquoiCaLag.exe` tourne pendant que vous jouez. À la fin de la partie, il affiche seulement :
1. **ce qui ne va pas** : le composant en cause et la caractéristique précise qui pose problème ;
2. **ce qu'il faudrait** : la valeur minimale de cette caractéristique, dans l'unité de la fiche constructeur.
   Vous comparez cette valeur avec la fiche du composant que vous envisagez ;
3. **la configuration nécessaire pour ce jeu** : cœurs, GHz, RAM, VRAM, TFLOPS et lecture disque qu'il faut pour jouer comme cette partie.

Pendant la partie, aucune mesure n'est affichée : seulement le nombre de saccades détectées, de lags signalés et la durée.

## Application autonome
- Un seul fichier, `PourquoiCaLag.exe`. Rien à installer, rien à télécharger (.NET Framework 4.8 est dans Windows 10/11).
- PresentMon 2.6.0 d'Intel (mesure image par image, licence MIT) est intégré et extrait dans `%LOCALAPPDATA%\DetecteurLags\`.
- L'exe demande les droits administrateur (nécessaires à PresentMon et aux compteurs du processeur).
- Mise à jour : au lancement, le logiciel regarde s'il existe une release plus récente sur GitHub. Si oui, il la propose ; en acceptant, il télécharge `PourquoiCaLag.exe`, vérifie sa taille et son empreinte SHA-256 publiée avec la release, remplace l'exe et se relance. Le dossier `sessions` (parties enregistrées) n'est pas touché. Sans connexion, rien ne s'affiche.
- SmartScreen peut bloquer (application non signée) : « Informations complémentaires » puis « Exécuter quand même ».
- Thème sombre, net à toutes les échelles d'affichage de Windows (100 %, 125 %, 150 %…).
- Icône : le nom « POURQUOI ÇA LAG » est inscrit sur les tailles 96, 128 et 256 px (« Grandes » et « Très grandes icônes » de l'Explorateur). Les tailles 16 à 80 px (bureau, barre des tâches, titre de fenêtre) gardent seulement le tracé : un texte y ferait moins de 5 px de haut, illisible.

## Utilisation
1. Cliquer sur **Démarrer** (avant ou après le lancement du jeu). Le jeu est détecté tout seul.
2. Jouer au moins 10 minutes là où les lags arrivent. Appuyer sur **F8** à chaque lag ressenti (un bip confirme).
3. Fermer le jeu ou cliquer sur **Arrêter** : le verdict s'affiche.
- **Mon setup idéal** affiche, dans un écran à part, la configuration qui fait tourner toutes vos parties enregistrées, sur tous vos jeux :
  pour chaque pièce séparément, la valeur la plus exigeante parmi les parties, et le jeu qui l'exige. Elle se met à jour à chaque partie
  (aussi enregistrée dans `sessions\setup-ideal.txt`).
- **Rapport** ouvre le rapport texte détaillé.
- **Exporter constat** enregistre le constat de la partie **où vous voulez** (fichier texte `.txt`, lisible par ChatGPT, Claude, Gemini
  ou toute autre IA, et par le Bloc-notes). Joignez-le à une conversation avec une IA : il contient toutes les mesures
  (matériel, pilotes, images, saccades, mesures pendant et hors lags, chronologie) et demande à l'IA de refaire l'analyse elle-même,
  puis seulement ensuite de comparer avec le verdict du logiciel, placé à la fin du fichier.

## Ce que le logiciel peut désigner, et la valeur donnée
| Composant | Caractéristique en cause | « Il faudrait » |
|---|---|---|
| GPU | Quantité de VRAM | VRAM ≥ X Go (besoin mesuré, débordement en RAM compris, + 15 %) |
| GPU | Bande passante mémoire | ≥ X Go/s (seulement si les saccades viennent du GPU) |
| GPU | Puissance de calcul | Puissance FP32 ≥ X TFLOPS (à génération égale) |
| GPU | Chaleur / limite de puissance | Rien à acheter : refroidissement |
| CPU | Vitesse d'un cœur | Fréquence max par cœur ≥ X MHz (à génération égale) ; plus de cœurs n'aide pas |
| CPU | Cache L3 | L3 ≥ X Mo (si les compteurs du processeur sont accessibles) |
| CPU | Nombre de cœurs (rempli par le jeu lui-même) | Threads ≥ X, avec au moins autant de cœurs physiques qu'aujourd'hui |
| CPU | Bridage chaleur / puissance | Rien à acheter : refroidissement, limites PL1/PL2 |
| RAM | Quantité / simple canal | RAM ≥ X Go en 2 modules |
| Disque | HDD saturé | Un SSD, n'importe lequel |
| Disque | SSD lent (plus de 5 ms) | D'abord vérifier espace libre, température, santé ; sinon aléatoire 4K ≥ X IOPS ou séquentielle ≥ X Mo/s |
| Disque | Occupé par un autre programme | Rien à acheter |
| Jeu | Saccades sans pièce saturée, écart trop grand pour une pièce, ou lags sans aucune des causes trouvées (chargements) | Aucune pièce : mise à jour du jeu / pilote, cache de shaders |
| Pilote | Pilote qui bloque un cœur (nommé : ex. `ACPI.sys`, `nvlddmkm.sys`, Wi-Fi…) | Rien à acheter : corriger ce pilote |
| Programmes | Autres programmes qui prennent le processeur (nommés, avec leur durée) | Rien à acheter : les fermer pendant le jeu |
| Réglages | Batterie, mode d'alimentation | Rien à acheter |

## Comment le verdict est établi
- **Saccade** : image d'au moins 20 ms, 2,5 fois plus longue que la moyenne des images précédentes et d'au moins 12 ms de plus.
  Un changement durable de FPS (menu à 200 FPS puis jeu à 40 FPS) n'est pas une saccade : si les 5 secondes suivantes restent aussi lentes, l'événement est écarté.
- **Valeur pour le CPU et le GPU** : avec la pièce plus rapide, 9 saccades sur 10 doivent durer au plus 1,5 fois le temps d'image habituel
  d'aujourd'hui (celui des 2 secondes avant chaque saccade). Si l'écart dépasse ×2, aucune mise à niveau raisonnable ne suffit : c'est le jeu.
- **Saccades de calcul sans cœur plein** : si les saccades sont du calcul du jeu sur le processeur mais qu'aucun cœur n'est plein le reste du temps,
  la carte « vitesse d'un cœur » est « à surveiller » : elle donne la vitesse nécessaire et combien d'images lourdes un cœur 1,5 fois plus rapide
  ferait au mieux passer sous ce seuil. La cause première reste le jeu quand l'écart dépasse ×2.
- **Aucun conseil de réglage du jeu** : le logiciel ne propose jamais de baisser la qualité graphique ; il dit ce qui cause les lags et quelle pièce, ou quel programme, y remédierait.
- **VRAM** : en cause seulement si elle déborde en RAM au moment des lags. Pleine sans débordement : « à surveiller », sans certitude.
  Si la VRAM déborde, la puissance de calcul du GPU n'est pas jugée : régler la VRAM d'abord.
- **Pilotes** : le logiciel mesure lui-même, pendant la partie, le temps passé dans chaque pilote (DPC et interruptions),
  comme LatencyMon. Un pilote est en cause s'il occupe plus de 15 % d'un cœur ou bloque 4 ms ou plus d'un coup au moment des lags,
  bien plus souvent qu'ailleurs. Le verdict nomme le pilote, dit à quoi il sert et quoi faire ; le rapport liste tous les pilotes mesurés.
  Sans cette mesure, le compteur de Windows (approximatif) ne donne qu'un « à surveiller ».
- **Processeur plein** : attribué au jeu seulement si le jeu en prend au moins autant que tous les autres programmes réunis.
  Sinon ce sont les autres programmes qui sont en cause (carte « Programmes en arrière-plan », avec leurs noms et le nombre d'images ralenties pendant ce temps).
- **RAM** : en cause si moins de 700 Mo libres, ou si Windows relit des pages sur le disque alors que la RAM libre est sous 10 %.
  (Des pages relues avec beaucoup de RAM libre sont des fichiers lus par le jeu, pas un manque de RAM.)
- **Bande passante du GPU** : nvidia-smi donne la durée d'activité de la VRAM, pas un débit. Elle n'est mise en cause que si les saccades viennent du GPU.
- **Perte due à la chaleur** : le verdict donne le pourcentage de fréquence perdu par le GPU et le processeur quand ils sont bridés,
  à charge égale, par rapport à leur fréquence sans bridage thermique pendant la même partie (pas par rapport au maximum théorique de la puce,
  qu'un GPU de portable chargé n'atteint pas sous sa limite de puissance). Quand le GPU limite les FPS, les FPS baissent au plus de ce pourcentage.
  La perte est aussi donnée en images par seconde, calculée avec les FPS mesurés pendant les secondes où la pièce était bridée.
- **Le jeu lui-même** : les lags qui arrivent sans aucune des causes retenues (à ± 1 s) sont comptés. À partir de 3, la carte du jeu les signale
  (« à surveiller » s'ils sont moins d'un quart des lags, « en cause » au-delà), avec leurs instants et ceux où le jeu lisait beaucoup le disque (chargements).
  Avec 1 ou 2 lags sans cause, la carte du jeu est « à surveiller », sans « Il faudrait » : ces lags sont datés, et attribués au jeu par élimination
  quand aucun facteur du PC (processeur plein, autre programme, RAM, disque, pilote, bridage, VRAM débordée, batterie) n'est présent à ce moment.
- **Chargements du jeu** : quand le jeu lit beaucoup le disque au moment des lags (plus de 15 Mo/s, bien plus souvent qu'ailleurs)
  et que le disque répond vite (moins de 5 ms), la carte du jeu le dit : ce sont des à-coups de chargement du jeu, pas un disque trop lent.
- **« Il faudrait »** n'apparaît que pour une pièce liée aux lags. Une carte « à surveiller » sans lien avec les lags n'en a pas.
- **En bas du verdict** : « Pas en cause dans les lags » (vérifié) et « Non jugé » (pas mesuré, ou trop peu de lags pour trancher).
- **Disque** : un SSD qui répond en moins de 5 ms au moment des lags est jugé suffisant.
- **Lecture** : chaque explication est découpée en lignes courtes, une idée par ligne (à l'écran et dans les fichiers).
- **Moins de 3 lags** dans la partie : aucune pièce n'est déclarée en cause, seulement « à surveiller ». Rejouer plus longtemps.

## Configuration nécessaire pour ce jeu
Un tableau sous le verdict (aussi dans le rapport et dans le constat exporté) donne, pour le jeu de la partie, des valeurs de fiche technique,
pas des noms de pièces. Il vaut pour **les FPS obtenus pendant cette partie, avec les mêmes réglages et la même résolution**.
Une pastille verte indique que ce PC a déjà la valeur, orange qu'il ne l'a pas.

| Ligne | Calcul à partir des mesures |
|---|---|
| Processeur : cœurs (ou threads) | travail du jeu 9 secondes sur 10, en cœurs pleins, occupés à 80 % au plus ; au moins les threads actifs du jeu + 1 |
| Processeur : vitesse d'un cœur | fréquence mesurée × charge du thread le plus chargé du jeu (9 s sur 10) / 90 % |
| Mémoire vive (RAM) | RAM max du jeu + environ 4 Go pour Windows, arrondie à 8 / 16 / 32 / 64 Go |
| Mémoire vidéo (VRAM) | VRAM max demandée par le jeu, débordement en RAM compris, + 15 % |
| GPU : puissance de calcul | TFLOPS FP32 à la fréquence tenue en jeu × part du temps où le GPU travaillait |
| Stockage : lecture | Mo/s lus sur le disque du jeu pour le jeu, et IOPS de ce disque ; SSD nécessaire au-delà de 200 Mo/s ou 200 IOPS |

- GHz et TFLOPS du tableau sont ceux de ce PC. Sous le tableau, **« Même besoin, autres générations »** les convertit pour chaque génération
  de processeur (une ligne par génération, Intel 9e gén. à Core Ultra 200 et AMD Ryzen 3000 à 9000, plus celle de ce PC si elle est plus ancienne : GHz de fréquence turbo max de la fiche) et de GPU
  (GeForce GTX 10 à RTX 50, Radeon RX 5000 à 9000, Intel Arc A et B : TFLOPS FP32 de la fiche). C'est un ordre de grandeur, à environ 20 % près :
  - processeurs : score PassMark mono-thread divisé par la fréquence turbo max, médiane de modèles de bureau de chaque génération (cpubenchmark.net, décembre 2026) ;
  - GPU : score 3DMark Time Spy graphique divisé par les TFLOPS FP32 de la fiche, médiane des cartes de bureau de chaque génération (classement ComputerBase, août 2025) ;
  - sur les Intel 12e gén. et plus récents, ne compter que les cœurs performants (P-cores).
- **Cliquer sur une génération** déplie ses modèles de bureau (variantes F / KF regroupées), avec leur fréquence turbo max et leurs cœurs
  (processeurs), ou leurs TFLOPS FP32 et leur VRAM (GPU). Pastille verte : le modèle atteint la fréquence de la génération et le nombre de
  cœurs nécessaire (GPU : les TFLOPS et la VRAM) ; en orange, la valeur qui manque. Le nombre de cœurs nécessaire est recalculé pour chaque modèle :
  le travail du jeu, ramené à la vitesse d'un de ses cœurs (un cœur plus rapide en fait plus), divisé par 0,8, et au moins un cœur par thread actif du jeu ;
  seuls les cœurs performants (P) comptent. Processeurs rangés par gamme (i3 → i9, Ryzen 3 → 9), GPU par TFLOPS. La ligne « ce PC » reprend les valeurs mesurées en jeu
  et se place à son rang (GPU : selon ses TFLOPS en jeu).
  Les X3D (grand cache L3) vont souvent plus vite en jeu que leur fréquence ne l'indique ; un GPU pour portable a moins de TFLOPS que la version de bureau du même nom.
- **Bureau / Portable** : un choix discret en haut de chaque colonne (processeur, GPU) affiche les modèles de bureau ou les modèles pour portable.
  Par défaut, il est réglé sur le type détecté sur ce PC, séparément pour le processeur et le GPU (d'après leur nom : i7-9750H, Ryzen 7 4800H,
  « Laptop GPU », RX 6800M…). Les besoins par génération sont les mêmes : seule la liste des modèles change.
  - Processeurs portables : séries H, HX, HS (et Core Ultra V) d'Intel 9e gén. à Core Ultra 200 et d'AMD Ryzen 3000 à Ryzen AI 300 / 9000HX.
    Leur fréquence turbo n'est tenue qu'avec une alimentation et un refroidissement suffisants.
  - GPU portables : GeForce RTX 20 à RTX 50, Radeon RX 6000M / 6000S et 7000M / 7000S, Intel Arc A (pas de fiche fiable trouvée pour GTX 10, GTX 16 et RX 5000M).
    Leur puissance dépend de celle que le fabricant du portable donne à la carte (TGP) : la fourchette de TFLOPS va de la version la moins puissante
    à la plus puissante (fréquences boost des comparatifs Nvidia). Pastille mi-verte, mi-orange : le modèle ne suffit que dans ses versions les plus puissantes.
  Les rapports texte (rapport.txt, constat.txt) gardent une ligne par génération, sans la liste des modèles.
- Non comptés : les autres programmes ouverts pendant la partie, et les à-coups de chargement du jeu, qu'aucune configuration raisonnable ne supprime.
- Quand le GPU limite les FPS, le thread le plus chargé attend peut-être le GPU : la vitesse de cœur nécessaire peut être plus basse que celle indiquée.
- Pas de colonne « pour plus de FPS » : quand le GPU limite, ce que le processeur ferait de plus ne se mesure pas.

## Limites
- **TFLOPS et MHz entre générations** : une génération plus récente ne fait pas le même travail par MHz ou par TFLOPS. Les équivalences entre générations sont un ordre de grandeur (environ 20 %), tirées de tests qui ne sont pas le jeu ; un processeur à très gros cache L3 va plus vite en jeu que son score ne l'indique. Quand la fréquence demandée dépasse celle de tout processeur, le logiciel le dit : seule une génération plus récente pourrait suffire.
- Le cache L2 ne se mesure pas séparément. Le cache L3 nécessite l'accès aux compteurs du processeur (souvent bloqué si l'isolation du noyau / Hyper-V est active) ; sinon il est indiqué « Non mesuré ».
- Les valeurs constructeur des SSD sont des maximums en conditions idéales : le minimum donné prend déjà une marge ×2.
- Mesures système une fois par seconde. Le lag réseau n'est pas mesuré.
- Si Windows masque l'adresse des pilotes (certaines versions de Windows 11), les durées sont mesurées mais les pilotes ne sont pas nommés ; le logiciel le signale.
- PresentMon et nvidia-smi sont fermés avec le logiciel, même s'il plante ou est arrêté de force ; ses traces Windows sont fermées au plus tard au démarrage suivant.
- Vérifié sur 16 parties simulées (cas sains, GPU, CPU, jeu, VRAM, disque, pilote, changement de FPS, horloge décalée, peu de lags)
  et sur 5 parties réelles (Silent Hill 2, 3 décembre 2026), où la mesure des pilotes (y compris par cœur) et des compteurs du processeur a fonctionné.

## Compiler depuis les sources
Prérequis : SDK .NET 8 ou plus récent (Windows ou Linux ; la cible reste .NET Framework 4.8 grâce au paquet `Microsoft.NETFramework.ReferenceAssemblies`).

```
dotnet build -c Release
```

L'exe est produit dans `bin/Release/net48/PourquoiCaLag.exe`. PresentMon 2.6.0 (`outils/PresentMon-2.6.0-x64.exe`, publié par Intel :
[GameTechDev/PresentMon](https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0)) est intégré dans l'exe comme ressource.

`icone.py` (Python + Pillow, police Inter) régénère `icone.ico` et `icone.png`.

## Licence
Code de Pourquoi ça lag : licence MIT (voir `LICENSE`).
PresentMon : © Intel Corporation, licence MIT (voir `outils/PresentMon-LICENSE.txt` et `THIRD-PARTY-NOTICES.md`).
