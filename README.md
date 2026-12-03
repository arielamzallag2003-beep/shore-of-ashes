# The Shore of Ashes

Simulation GPU de sable et d'eau par automate cellulaire, écrite en compute shaders HLSL sous
Unity 6 (`6000.6.0f1`, **URP 17.6**), en **deux mondes** qui partagent la même physique : un volume
**3D** rendu par lancer de rayons dans les voxels, et une coupe **2D** rendue en pixel art éclairé
(section 12). `Tab`, ou le bouton du HUD, passe de l'un à l'autre.

Rapport de TP — *Atelier Computer Graphics Avancées*, ESGI.

![Rendu 3D](verification_seed.png)

![Rendu 2D](verification_seed_2d.png)

---

## 1. Lancer le projet

Ouvrir le dossier avec Unity `6000.6.0f1`, puis la scène
`Assets/_Project/Scenes/ShoreOfAshes.unity` (3D) ou `ShoreOfAshes2D.unity` (2D) et appuyer sur
Play. `Tab` passe d'un monde à l'autre en cours de jeu.

- **Shore of Ashes → Rebuild Scenes** reconstruit intégralement les deux scènes et leurs assets
  depuis le code, et les inscrit toutes deux dans les Build Settings (nécessaire au passage 2D ⇄ 3D).
- **Shore of Ashes → Run Verification** relance la batterie de tests de la section 7.

### Commandes

| Entrée | Effet |
|---|---|
| Clic gauche | déposer de la matière (sur la face visée, ou **en plein vide**) |
| Clic droit | effacer le voxel visé |
| Clic milieu, ou Alt + clic gauche | orbiter la caméra |
| Molette | zoom |
| Maj + molette | taille du pinceau |
| `1` … `8` | choisir le matériau |
| `E` / `Maj+E` | poser un émetteur permanent / tout effacer |
| `B` | lâcher un rocher |
| `Espace` | pause / reprise |
| `.` | avancer d'un seul pas |
| `R` | régénérer la scène de départ |
| `C` | vider le volume |
| `O` | afficher les chunks réveillés |
| `F` | recentrer la caméra |
| `[` `]` | ralentir / accélérer le temps |
| `;` `'` | refroidir / réchauffer l'ambiance |
| `Tab` | passer au monde 2D / 3D |

### Les deux cadrans du monde

Deux réglages gouvernent tout le reste, et ils sont en haut du panneau de droite avec leur valeur
affichée — la poignée d'un curseur ne dit pas qu'elle vaut 20 °C.

**Le temps.** Le nombre de pas est un entier, donc descendre sous un pas par image demande de
reporter le reste d'une image à l'autre. Sans ce report, le réglage le plus lent restait à quatre
pas par image : un bloc de glace disparaissait avant qu'on ait eu le temps de le regarder. À ×0,05
on suit une avalanche grain par grain.

**La température ambiante.** Tout relaxe vers elle, donc ce seul curseur décide de la nature de la
scène. Mesuré, sur la même flaque d'eau : **−30 °C → glace, 160 °C → vapeur, 20 °C → eau**. Ce n'est
pas un effet ajouté par-dessus, c'est la conséquence des points de fusion et d'ébullition tabulés.

### Le geste central

Viser le vide et maintenir le clic **verse de la matière depuis le haut**. Quand le rayon ne touche
rien, le pick retombe sur le point du rayon le plus proche du centre du volume au lieu de refuser de
peindre.

**Le pinceau maintenu verrouille sa profondeur.** Il peignait à chaque frame au point renvoyé par le
pick, c'est-à-dire sur la première surface rencontrée par le rayon. Or la sphère peinte à la frame N
*est* cette surface à la frame N+1 : la cible avançait d'un rayon de pinceau vers la caméra à chaque
frame, et le trait devenait un pilier pointé sur l'écran (la gomme faisait l'inverse et forait tout
le volume). Désormais un trait (`BrushStroke`) fixe sa profondeur au clic, ignore toute surface
située à moins d'un rayon de ses derniers tampons (sa propre matière, ou le cratère qu'il vient de
creuser), n'adopte une surface **plus proche** que si le curseur bouge, et ne se réancre jamais sur
le repli « espace vide ». Le pinceau ne remplit plus que l'air et les gaz — il n'écrase plus la dune
sur laquelle on peint — et le pick traverse les gaz. Le test headless reproduit le bug sur GPU :
55 cellules parcourues vers la caméra en 90 frames avec l'ancien comportement, 0 avec le nouveau.

Sans cela le pinceau ne pouvait se poser que sur une surface existante — et comme le monde démarrait
vide, la seule cible était le sol : on ne pouvait qu'y étaler une couche. Le remplissage initial
(une berge de cendre, une nappe d'eau, une petite bouche de lave) répond au même problème : une
boîte vide est une mauvaise première image, on n'y lit ni l'échelle ni ce qu'il y a à faire.

Une bulle translucide marque en permanence l'endroit où le pinceau va agir (pendant un trait,
l'endroit où il peint *réellement*) — sans elle on peint à
l'aveugle dès qu'aucune surface ne donne l'échelle. Et la caméra tourne autour du **tiers inférieur**
du volume, pas de son centre géométrique : la matière tombe, elle vit en bas, et pivoter autour du
milieu cadrait surtout du ciel vide.

Le HUD (UI Toolkit, UXML + USS) expose la résolution, les sous-pas, la pression, la gravité, le vent
et tout le post-traitement.

### Paquets

Les deux seules dépendances externes, toutes deux **livrées avec l'éditeur** (aucun téléchargement) :

- **Input System** `1.20.0`. L'ancien Input Manager est déprécié sous Unity 6. À noter que la version
  1.14 du paquet ne compile pas avec Unity 6.3 — elle utilise des API que 6.3 a passées en erreur —
  d'où l'épinglage en 1.20.0.
- **URP** `17.6.0`. Le pipeline intégré est marqué obsolète par Unity Hub.

Le passage à URP n'a touché **qu'un seul fichier de rendu**. Toute la chaîne — les dix-sept kernels,
le lanceur de rayons, le solveur de pression, le bloom — écrit dans une simple `RenderTexture` et
n'a aucune opinion sur la façon dont elle arrive à l'écran. Sous le pipeline intégré c'était trois
lignes d'`OnRenderImage` ; c'est désormais un blit de *render graph* dans `SimPresentFeature`, la
seule classe du projet qui sache quel pipeline tourne.

---

## 2. Représentation des données

Une cellule tient dans **un seul `uint`** :

| bits | champ |
|---|---|
| 0–7 | identifiant de matériau |
| 8–15 | température |
| 16–23 | graine de variation (teinte par cellule) |
| 24–31 | drapeaux : `WET`, `MOVED`, et un **compteur de chute** sur 3 bits |

**Vingt-neuf matériaux**, dont l'indice 0 est l'**air** et non le vide. C'est le choix qui rend la
physique honnête : l'air a une densité réelle (0,0012 g/cm³), donc l'unique règle « la plus dense
des deux cellules finit en bas » produit le sable qui coule, l'hydrogène qui monte et le **dioxyde
de carbone qui s'accumule au sol**, le tout à partir de valeurs tabulées et non de cas particuliers.
L'ancien montage « vide + densités négatives » ne pouvait tout simplement pas exprimer un gaz plus
lourd que l'air.

Les densités sont réelles (g/cm³, en vrac pour les granulaires) et les températures de transition
sont celles des vraies substances.

| Préréglage | Volume | Cellules | Mémoire |
|---|---|---|---|
| Small | 96³ | 884 k | 10 Mo |
| Medium | 160³ | 4,1 M | 46 Mo |
| Large | 224³ | 11,2 M | 128 Mo |

---

## 3. Les race conditions : automate de Margolus en 3D

C'est le cœur du sujet.

Un groupe de threads traite exactement un chunk de 8³ cellules : `[numthreads(4,4,4)]`, 64 threads,
un bloc 2 × 2 × 2 chacun.

Le volume est découpé en **blocs 2 × 2 × 2, et un thread possède un bloc de façon exclusive**. Il lit
exactement les huit cellules de son bloc, applique la règle, et réécrit exactement ces huit cellules.
**Aucun autre thread du dispatch ne lit ni n'écrit ces cellules.**

Il n'y a donc pas de race condition à corriger : il n'y en a pas. Pas d'atomiques, pas de verrou.
**L'argument n'a jamais dépendu de la dimension**, seulement de l'exclusivité — passer de 2D à 3D ne
l'a pas affaibli d'un iota, il a seulement fait passer le bloc de 4 à 8 cellules.

### Conséquence : mise à jour **en place**

Puisqu'un thread est seul à lire *et* à écrire ses huit cellules, le double buffer est inutile. Ce
n'est pas qu'une économie de mémoire : c'est ce qui rend l'ordonnanceur correct. Avec un ping-pong,
tout chunk sauté par le dispatch indirect deviendrait obsolète dès l'échange des buffers, et « ne
simuler que les chunks réveillés » aurait exigé une recopie complète du volume à chaque pas —
annulant l'essentiel du gain. En place, un chunk non traité conserve simplement ses données.

### Huit phases, et pas de coque

L'origine des blocs tourne sur **huit décalages**, un par coin du cube 2 × 2 × 2, pour que la matière
ne reste pas prisonnière de parois de blocs figées.

Seul le **sol** est solide. Il n'y a délibérément aucune coque autour du volume : la matière ne peut
pas s'échapper de toute façon, puisqu'un bloc débordant lit les cellules extérieures comme un mur
immobile et refuse tout échange ; et les cellules des faces minimales ne sont pas orphelines non plus,
un décalage de phase nul les couvre, elles se mettent simplement à jour une phase sur deux.

> Une version antérieure enveloppait le volume d'obsidienne « par sécurité ». En 3D cela rend toute la
> simulation invisible : on regarde l'extérieur d'une boîte fermée. C'est exactement ce qu'a montré le
> premier rendu de test.

### Les règles

Toutes les règles de déplacement sont des **échanges**. La conservation de la matière est donc un
invariant de l'étage de mouvement, et non une propriété à vérifier après coup.

1. **Chute** — la densité décide du sens, colonne par colonne : la même ligne de code fait couler le
   sable dans l'eau et **monter** la vapeur (0,59 g/cm³ contre 1,2 pour l'air). Elle décide aussi de
   la **vitesse** : la probabilité d'échange vaut `saturate(2·A) / (1 + traînée)`, où
   A = (ρ₁ − ρ₂)/(ρ₁ + ρ₂) est le nombre d'Atwood (la part de gravité qui reste après la poussée
   d'Archimède) et la traînée suit la viscosité du fluide traversé (gaz 0, eau 6, huile 24, lave 120).
   Le sable tombe dans l'air à pleine vitesse et sédimente ~10× plus lentement dans l'eau ; deux
   grains ne passent jamais l'un à travers l'autre (il faut qu'un des deux soit un fluide).
2. **Glissement diagonal** — en 3D une cellule haute a *trois* cellules basses candidates au lieu
   d'une de chaque côté. Une poudre ne peut que **contourner un angle**, jamais le traverser : la
   case latérale doit être libre en plus de la diagonale. Sans cette condition, un talus s'éboule
   indéfiniment, n'atteint jamais son angle de repos, et ses chunks ne s'endorment jamais — c'est
   exactement ce qu'a révélé le test de mise au repos en 2D.
3. **Écoulement latéral** — un liquide ne s'étale que s'il **repose** sur quelque chose où il ne peut
   pas tomber ; un gaz plus lourd que l'air (CO₂) fait de même et **coule au sol** ; un gaz léger
   s'étale librement sous un plafond et un peu en montant, ce qui élargit le panache.
4. **Impact** — chaque cellule porte un compteur de chute saturant. Une cellule qui tombait depuis
   plusieurs pas et se retrouve bloquée vient d'atterrir, et renvoie une partie d'elle-même vers le
   haut. **L'éclaboussure est un échange, pas une création** : un impact conserve donc la matière
   comme toutes les autres règles. Seule la matière chaude crée en plus une étincelle à partir du
   vide — la seule exception cosmétique de toute la simulation, et la raison pour laquelle le
   recensement cendre/eau reste exact.
5. **Réactions et humidité** — lave + eau → croûte de pierre + vapeur, braise + eau → cendre,
   condensation de la vapeur sur les surfaces froides, et l'eau qui **imbibe** le sable (voir 3 bis).

Chaque sous-étage parcourt les quatre colonnes dans un ordre mélangé par hachage et **mute le bloc
dans les registres au fur et à mesure**. Traiter séquentiellement à l'intérieur d'un thread supprime
toute la classe de conflits « deux cellules ont choisi la même destination » qu'un voisinage 3D
créerait — et ne coûte rien, puisque le bloc ne quitte jamais les registres.

### Réduire les `if`

Avant toute règle, `KSimulate` teste si le bloc **peut** changer :

```hlsl
if (BlockIsInert(grid)) return;   // une seule substance, à l'ambiante, rien ne tombe, aucun seuil atteignable
```

L'intérieur d'une dune ou d'un lac — la majorité des blocs d'un chunk réveillé — saute alors
mouvement, chimie et conduction d'un coup : le coût suit la surface qui bouge, pas le volume. C'est
la forme concrète du « réduire les if » du cours. Dans l'étage de réaction, un bloc homogène saute de
même les douze consultations de la table.

---

## 3 bis. La chimie : des tables, pas des `if`

Deux tables, aucune cascade de branches.

**1. Les changements d'état sont des scalaires par matériau.** Chaque substance porte les
températures auxquelles elle fond, gèle, bout et s'enflamme, et ce qu'elle devient. Le kernel
évalue les **mêmes quatre comparaisons** pour toute cellule : vingt-neuf matériaux coûtent ce qu'un
seul coûterait.

**2. La chimie par paires est une table dense** `MAT_COUNT × MAT_COUNT` (841 entrées, 26 Ko ; chaque
entrée porte aussi un plafond de température par côté, pour que la vapeur ne se condense que sur une
surface **froide**). L'eau
contre la lave, le sel contre la glace, l'acide contre l'acier : une seule lecture indexée. Un bloc
2×2×2 a douze paires adjacentes, et un bloc homogène — l'intérieur d'une dune, une nappe d'eau,
l'air libre — les saute entièrement.

Écrite en branches, cette quantité de réactions serait une chaîne que **chaque** thread parcourt
jusqu'au bout : exactement l'échec « réduire les if » que le cours signale. Ajouter une substance
coûte désormais une ligne de table.

### Ce que l'observation du réel a changé

Les règles ont été confrontées à des sources documentaires (USGS, encyclopédies, références de
physique et d'ingénierie). Ce qui a changé, et ce que vérifie maintenant le test headless :

- **Vapeur.** Le panache blanc n'est pas de la vapeur mais des gouttelettes qui se réévaporent dans
  l'air : il **monte puis s'estompe**, il ne retombe pas en pluie. La vapeur ne redevient liquide
  qu'au contact d'une surface froide (glace, pierre, verre, acier, eau froide), en lui cédant sa
  chaleur latente. Les gaz conduisent la chaleur ~25× moins que l'eau, ce qui laisse au panache le
  temps de monter. *Test : +27 cellules en 80 pas, zéro goutte d'eau formée.*
- **Sable et eau.** Le sable sédimente 20 à 40× plus lentement dans l'eau que dans l'air : ici ~10×.
  Le sable est poreux à 35-40 % : l'eau **s'y infiltre**, le grain fonce, le front humide descend
  (drainage) et s'étale lentement (capillarité) ; l'air chassé des pores remonte en **bulles**. Le
  sable humide est cohésif (talus presque verticaux, comme un château de sable), le sable saturé
  sous l'eau s'étale plus à plat que le sec. Une cellule de sable retient ~0,4 cellule d'eau.
- **Cendre et glace.** La cendre sèche flotte comme la pierre ponce, puis coule une fois gorgée
  d'eau (son poids inclut l'eau des pores). La glace (0,917) flotte : les lacs gèlent par le haut.
- **CO₂.** 1,5× plus dense que l'air : il coule, s'étale au sol et étouffe le feu.
- **Viscosités.** Le fer en fusion est presque aussi fluide que l'eau ; la lave basaltique,
  10⁵× plus visqueuse, rampe et s'empile.
- **Chimie corrigée.** La lave basaltique trempée donne une croûte de pierre (laves en coussins), pas
  de l'obsidienne, qui exige une lave riche en silice. Les acides courants épargnent le quartz, le
  verre et la roche silicatée ; sur l'acier ils dissolvent le fer et dégagent de l'**hydrogène** — pas
  de rouille. La cendre, alcaline, neutralise l'acide. La saumure bouillie laisse son sel. Les
  étincelles sont des paillettes de métal : elles **tombent**.

Limite assumée : il n'y a pas d'humidité de l'air, donc pas de brouillard qui sature ni de pluie ;
et l'humidité du sable est un seul bit (sec / humide), le caractère « saturé » venant du contexte
(un liquide dans le bloc).

### Une échelle de température réelle

Huit bits doivent couvrir du champ de neige au fer en fusion : l'échelle est linéaire de −50 °C à
1990 °C, soit 8 °C par niveau. C'est grossier — toute la plage liquide de l'eau tient en treize
niveaux — mais c'est une **vraie échelle**, ce qui permet de lire les points de fusion et
d'ébullition dans des tables plutôt que d'inventer des seuils.

### Trois erreurs de physique que les tests ont attrapées

- **La conduction dupliquait l'énergie.** Elle rapprochait chaque cellule du *maximum* du bloc : la
  froide gagnait, la chaude ne perdait rien. Avec la pierre qui fond à 1200 °C et la lave à 1250, ce
  gain gratuit a nourri un front de fusion sans fin — une petite bouche a rendu tout le volume en
  fusion (99 898 cellules à partir de 700). Relaxer vers la **moyenne** conserve l'énergie du bloc :
  une cellule chaude paie ce qu'elle réchauffe.
- **La trempe ne retirait pas de chaleur.** Lave + eau produisait sa croûte à la température de la
  lave — au-dessus de son propre point de fusion, si bien qu'elle refondait au pas suivant. La
  réaction semblait ne rien faire. Une trempe doit **emporter** la chaleur.
- **Les gaz ne bougeaient pas.** « Plus dense que » comparait avec une marge **absolue** de
  0,001 g/cm³ — plus que tout l'écart entre l'air (0,0012) et chacun des gaz. La vapeur restait là où
  on la peignait, le CO₂ ne descendait jamais, le feu ne montait pas. La marge est désormais relative
  (2 %), et un test vérifie que la vapeur monte.
- **La bordure du monde était un puits cryogénique.** La cellule sentinelle hors-grille était à la
  température 0, soit −50 °C, et n'étant jamais réécrite elle refroidissait éternellement tout ce
  qui la touchait : 10 301 cellules changeaient à chaque pas au repos, et l'eau du bord gelait.

Et une erreur de **chimie** : la lave, à ~1200 °C, ne peut pas fondre la silice, qui demande
1700 °C. Elle ne transforme donc pas le sable en verre, elle le fritte en roche. Faire du verre
demande une source plus chaude — le fer en fusion.

---

## 4. La pression : faire circuler l'information plus vite que la matière

Un bloc de Margolus déplace la matière d'une cellule par sous-pas. C'est pourquoi une nappe d'eau
mettait des milliers de pas à trouver son niveau : l'information « il y a une surface plus basse à
200 cellules de toi » devait s'y rendre par marche aléatoire.

La pression, elle, n'est pas de la matière et n'est pas soumise à cette limite. Un champ scalaire
hydrostatique est relaxé par **itérations de Jacobi** — un stencil ping-pong ordinaire, parfaitement
sûr puisque chaque thread n'écrit que sa propre cellule et se contente de lire ses voisines. Chaque
balayage porte l'information une cellule plus loin, et plusieurs balayages tournent par pas : le
champ dit donc à l'eau où est la pente bien avant qu'elle n'y arrive. Le gradient est ensuite injecté
comme un biais sur l'échange latéral.

C'est l'idée du champ de vitesse d'un solveur de Saint-Venant (Chentanez & Müller), ramenée à ce
qu'un automate à blocs peut consommer. Mesuré : la nappe passe d'un rapport d'aplatissement de 8,8 à
**32 en 2 000 pas** et 48 en 6 000, là où la diffusion locale seule en demandait 15 000.

---

## 5. Corps rigides et force de réaction

Un solide est une sphère qui écarte la matière. Le déplacement se fait **à l'intérieur du bloc**, par
un échange vers celle des huit cellules la plus éloignée du centre du solide — il obéit donc à la
même règle d'exclusivité que tout le reste et ne demande aucune synchronisation supplémentaire.

La **force de réaction** est l'autre moitié, et c'est le vrai sujet du papier de Pla-Castells : la
matière granulaire ne se contente pas d'être déplacée, elle repousse. Chaque cellule déplacée
contribue une impulsion dans la direction où elle a été poussée, accumulée par atomiques entières
(HLSL n'a pas d'atomiques flottantes) et rendue au corps rigide une frame plus tard via
`AsyncGPUReadback`. C'est ce qui fait qu'un rocher ralentit et se pose dans une dune au lieu de la
traverser.

**Deux pièges que les tests ont attrapés :**

- Un corps doit **réveiller les chunks qu'il recouvre**. Sans cela, un rocher lâché sur une dune
  stabilisée ne fait strictement rien : ces chunks dorment, `KSimulate` ne s'y exécute jamais, et la
  règle de déplacement n'est jamais atteinte. L'ordonnanceur et les corps rigides ne sont pas des
  fonctionnalités indépendantes — tout ce qui agit sur le volume depuis l'extérieur doit d'abord
  s'annoncer à la liste de réveil.
- La force doit être **lue avant d'être remise à zéro**. La relecture asynchrone est insérée dans
  le flux de commandes à l'endroit où on la demande ; elle l'était après le dispatch de remise à
  zéro, si bien qu'en jeu elle copiait toujours un buffer vide et que les rochers traversaient les
  dunes sans résistance. Le test, qui lisait le buffer directement, ne pouvait pas le voir.
- **Limite assumée :** un corps entièrement enfoui ne déplace rien. Le déplacement est un échange
  intra-bloc, et dans un milieu compact toutes les cellules d'un bloc sont du même matériau —
  échanger deux cellules identiques ne change rien. La matière ne peut être poussée que là où il
  existe localement un endroit où aller, c'est-à-dire à la surface libre. Traiter un corps enfoui
  demanderait un champ à longue portée, du même genre que celui de la pression.

---

## 6. Rendu : lancer de rayons dans les voxels

Un rayon par pixel, marché à travers le buffer de cellules. Pas de maillage, pas d'étage de sommets,
pas de matériau : **l'état de la simulation EST la scène**, lu directement dans le même
`StructuredBuffer` que l'automate écrit.

Le **saut de chunks vides** est ce qui rend cela abordable. Un rayon traversant l'air avance d'un
chunk entier (8 cellules) au lieu d'une cellule, en utilisant les drapeaux d'occupation que la
simulation entretient déjà (calculés par `KOccupancy` sur les cellules exactes du chunk : déduits
des blocs de Margolus, décalés d'une cellule une phase sur deux, ils rataient la première couche du
chunk, et des voxels posés là devenaient invisibles) — la même comptabilité qui permet à une dune stabilisée de ne rien coûter
à *simuler* la rend aussi bon marché à *traverser du regard*.

- Ombres portées par un rayon secondaire vers la lumière (même traversée).
- Ambiante d'hémisphère, teintée chaude par le bas.
- Les corps rigides sont dessinés **analytiquement** (une sphère est une quadratique) plutôt que
  voxelisés : ils n'ont jamais à être écrits dans le buffer de cellules puis nettoyés.
- Chaîne **dual-Kawase** à 5 niveaux en demi-résolution, puis un unique passage plein écran qui
  compose bloom, distorsion de chaleur, grain, vignette et tonemap.
- Le champ de chaleur voyage dans le **canal alpha** de la cible de scène : la distorsion suit donc
  les vraies braises, sans texture ni bande passante supplémentaire.

---

## 7. Vérification

`Shore of Ashes → Run Verification`, ou en ligne de commande :

```bash
Unity.exe -batchmode -projectPath "The Shore of Ashes" -executeMethod ShoreOfAshes.EditorTools.HeadlessVerification.RunAll -quit
```

Résultats mesurés sur **RTX 4060 Laptop, Direct3D12** :

```
--- kernel compilation ---
  20 / 20 kernels compilés (3D) + 13 (2D)

--- simulation ---
  peint : cendre 9 216, eau 5 600
  après 300 pas : cendre 9 216, eau 5 600
  [OK] cendre conservée exactement
  [OK] eau conservée exactement
  hauteur moyenne de la matière : 6,1 sur 96   -> elle est bien tombée

  cendre seule,   500 pas : 86 / 216 chunks réveillés
  cendre seule, 2 000 pas :  0 / 216            <- au repos, coût nul

  eau après   500 pas : empreinte 96x80, profondeur 10, aplatissement  8,8
  eau après 2 000 pas : empreinte 96x96, profondeur  3, aplatissement 32,0
  eau après 6 000 pas : empreinte 96x96, profondeur  2, aplatissement 48,0

--- corps rigides ---
  surface de cendre à y = 32 ; corps centré là, rayon 8
  cellules dans le corps : 643 -> 128
  [OK] le corps a dégagé 515 cellules de son volume
  force de réaction : (-74.8, -1491.5, -126.8), 2 803 poussées cumulées
```

**Conservation.** Le compteur ne dérive pas d'une seule cellule sur 300 pas : c'est l'invariant de
Margolus rendu observable, et non argumenté.

**Force de réaction.** Elle est dominée par −Y : la cendre a été poussée vers le bas, donc le corps
est poussé vers le **haut**. Le signe est le bon, la troisième loi de Newton est respectée.

### Performances (ms par pas de simulation)

| Préréglage | Volume | Chute libre | Stabilisé | Rapport |
|---|---|---|---|---|
| Small | 96³ (884 k cellules, 1 728 chunks) | 0,109 ms — 1 397 chunks | 0,036 ms — 0 chunk | ×3,0 |
| Medium | 160³ (4,1 M cellules, 8 000 chunks) | 0,228 ms — 4 464 chunks | 0,036 ms — 0 chunk | ×6,3 |
| Large | 224³ (11,2 M cellules, 21 952 chunks) | 0,481 ms — 9 104 chunks | 0,033 ms — 0 chunk | **×14,6** |

Le coût suit le **nombre de chunks réveillés, pas la taille du volume**. C'est le `O(N³/P)` du cours,
avec un `N³` réduit à la seule matière qui bouge.

### Trois optimisations

- **La pression était résolue vingt-quatre fois par image.** `RelaxPressure` vivait dans `Step()`, et
  quatre sous-pas à six balayages chacun donnaient vingt-quatre relaxations complètes par image —
  de loin le poste le plus cher de la simulation, pour un champ qui ne change presque pas d'un
  sous-pas au suivant. Il est désormais résolu **une fois par image** : six dispatchs au lieu de
  vingt-quatre. (Le tableau ci-dessus mesure `Step()` seul, qui ne contient donc plus la pression :
  une partie de l'écart avec les mesures précédentes vient de ce déplacement, le reste du fait qu'il
  y en a quatre fois moins.)
- **Les rayons d'ombre ont leur propre budget de pas** (64 au lieu de 384). Une ombre n'a qu'à
  trouver l'occlusion proche ; lui donner la marche complète doublait le coût de chaque pixel
  éclairé pour un détail invisible.
- **Une échelle de rendu** (`renderScale`, 0,75 par défaut, réglable dans le HUD). Le lancer de
  rayons est à un rayon par pixel : c'est le levier le plus direct sur la fréquence d'images, et la
  cible de présentation bilinéaire masque la différence bien mieux que le coût des rayons
  supplémentaires ne le justifie.

### Une fréquence d'images stable

Une moyenne élevée ne suffit pas : ce que l'œil voit, ce sont les écarts. Le test headless mesure
désormais 240 images du chemin réel du jeu (pinceau, pick, simulation, rendu), image par image :

| | médiane | p95 | pire image | déchets / image |
|---|---|---|---|---|
| avant | 2,44 ms | 2,71 ms | 9,35 ms | 1 331 octets |
| après | 2,32 ms | 2,50 ms | 4,35 ms | 0 octet |

- **Plafond d'images** (60 par défaut ; VSync, 30, 120 ou illimité dans le HUD). Sans plafond, le
  compteur oscillait entre des centaines d'images par seconde au moindre changement de charge ; avec
  un plafond sous la capacité de la machine, les moments lourds sont absorbés par la marge.
- **Résolution adaptative.** Si le temps GPU (FrameTimingManager) dépasse 85 % du budget pendant un
  tiers de seconde, l'échelle de rendu baisse de 10 % ; elle ne remonte qu'après deux secondes sous
  55 %. L'hystérésis est essentielle : un régulateur qui réagirait à chaque image ferait lui-même
  osciller la fréquence.
- **Zéro allocation par image.** `ComputeShader.SetInts(id, x, y)` alloue un tableau à chaque appel
  (`params int[]`), et chaque requête `AsyncGPUReadback` créait un délégué : des déchets que le
  ramasse-miettes repayait d'un coup, en saccade. Tableaux et délégués sont maintenant réutilisés.
- **Le recensement est étalé** sur une tranche de 8 cellules par image au lieu du volume entier
  toutes les 20 images : même coût total, plus de bosse périodique.
- **Préchauffage des kernels.** Le pilote construit le pipeline d'un kernel à sa première
  utilisation (~90 ms après une modification du shader). Un `DispatchIndirect` de zéro groupe au
  chargement le construit sans rien exécuter.

---

## 8. Inventaire des kernels

20 kernels pour le monde 3D (13 de plus pour le 2D, section 12), tous avec un `[numthreads]` explicite.

### `SandSim.compute` (15)

| kernel | numthreads | dispatch | rôle |
|---|---|---|---|
| `KClear` | 4×4×4 | direct, volume | remplir, poser le sol, semer les variations |
| `KPaint` | 4×4×4 | direct, **boîte du pinceau** | pinceau sphérique, réveil des chunks |
| `KSimulate` | 4×4×4 | **indirect** | le pas de Margolus, 1 thread = 1 bloc 2×2×2 |
| `KPressureJacobi` | 4×4×4 | **indirect** | un balayage de relaxation de la pression |
| `KPressureSync` | 4×4×4 | **indirect** | aligne les deux buffers de pression après le dernier balayage |
| `KClearPressure` | 256 | direct, volume | remet la pression à zéro sur « Effacer » (les deux buffers) |
| `KOccupancy` | 4×4×4 | **indirect** | « ce chunk contient-il de la matière ? », pavage exact du chunk, après chaque pas |
| `KClearChunkActivity` | 64 | direct, chunks | remise à zéro de l'activité |
| `KWakeSolids` | 64 | direct, chunks | réveiller ce que recouvre un corps rigide |
| `KMarkChunks` | 64 | direct, chunks | dilatation sur 26 voisins, vieillissement |
| `KCompactChunks` | 64 | direct, chunks | compactage des chunks réveillés |
| `KCensus` | 4×4×4 | direct, volume | recensement par matériau (sol exclu) |
| `KResetStats` | 29 | direct, 1 groupe | remise à zéro du recensement |
| `KResetSolidForces` | 64 | direct | remise à zéro des forces |
| `KPickRay` | 1 | direct, 1 thread | où pointe le curseur |

### `VoxelRender.compute` (1)

| kernel | numthreads | rôle |
|---|---|---|
| `KRaymarch` | 8×8 | un rayon par pixel, ombrage, ombres, corps rigides analytiques |

### `Bloom.compute` (4)

`KBrightPass`, `KDownsample`, `KUpsample`, `KComposite` — 8×8, chaîne dual-Kawase et composition.

### Discipline de binding

`SetFloat` / `SetInt` / `SetVector` sont **globaux au fichier**, mais `SetBuffer` et `SetTexture` se
lient **par index de kernel**. Un oubli ne produit **aucune erreur** : le kernel lit des zéros. Tous
les bindings passent donc par `GpuResources.Bind(shader, kernel)`, et `ShaderIDs` met en cache chaque
`PropertyToID` et chaque `FindKernel` au démarrage.

> Pire encore que des zéros : un `StructuredBuffer` **déclaré mais non lié** ne se contente pas de
> lire zéro dans le kernel de rendu, il fait tomber le dispatch entier et l'écran devient noir. C'est
> ce qui est arrivé en ajoutant les corps rigides au renderer, et c'est pourquoi les buffers de
> solides sont désormais alloués par `GpuResources` et liés en permanence, même sans aucun corps dans
> la scène.

---

## 9. Réponses aux points du sujet

| Point soulevé en cours | Traitement dans le projet |
|---|---|
| **Race conditions** | Blocs de Margolus 2×2×2 : possession exclusive par thread. Aucune atomique de synchronisation, mise à jour en place. |
| **Compartimenter les traitements séquentiels** | La chaîne activité → réveil des solides → compaction → `CopyCount` → pression → simulation → dilatation est une suite de kernels séparés à dépendances explicites. |
| **Dispatchs contrôlés et paramétrés par les updates** | `DispatchIndirect` piloté par le compteur d'append ; pinceau dispatché sur sa seule boîte englobante. |
| **Attention aux boucles (branching)** | Sortie anticipée de l'étage de réaction, table de matériaux plutôt que cascade de `if`, boucles `[unroll]` de longueur fixe. |
| **Pas d'aléatoire natif** | Hachage PCG de `(coordonnée 3D, image, phase, sel)`. Déterministe et reproductible. |
| **Synchronicité** | Recensement, position du curseur et forces de réaction remontent tous par `AsyncGPUReadback`, jamais par `GetData`. `GetData` n'apparaît que dans les tests, où bloquer est le bon compromis. |
| **Obstacles** | Matériaux `STATIC` refusés par le prédicat d'échange ; sol inerte en pierre ; corps rigides sphériques. |
| **Récupérer des informations du GPU** | Recensement par `InterlockedAdd` avec réduction en mémoire partagée : 64 cellules partagent 10 atomiques globales au lieu d'en émettre 64. |
| **Libérer les buffers** | `GpuResources` est `IDisposable`, libéré depuis `OnDisable` ; cibles de rendu idem. |

---

## 10. Références

- **Programmation et utilisation des Compute Shaders** — support de cours, ESGI. Énoncé du TP.
- Pla-Castells, García-Fernández, Martínez-Durá, ***Physically-Based Interactive Sand Simulation***,
  Eurographics 2008. Automate cellulaire de tas de sable, et surtout : leur schéma d'implémentation
  maintient une **liste de cellules actives** et ne met à jour que celles-là — précédent direct de
  l'ordonnanceur par chunks, ici porté d'une liste CPU par cellule à une compaction GPU par chunk
  alimentant un dispatch indirect. Leur modèle de force de réaction sol-outil est la source de la
  section 5.
- Chentanez, Müller (NVIDIA), ***Real-time Simulation of Large Bodies of Water with Small Scale
  Details***, SCA 2010. Équations de Saint-Venant sur champ de hauteur. Modèle différent du nôtre,
  mais c'est de là que vient l'idée centrale de la section 4 : faire circuler l'information de niveau
  par un champ, beaucoup plus vite que la matière qu'il pilote.

---

## 11. Limites et suites possibles

- **Une seule température ambiante.** Chaque cellule, même au cœur d'une coulée de lave ou d'un
  bloc de glace, se rapproche d'un niveau de l'ambiante avec une probabilité fixe à chaque pas
  (`AMBIENT_EXCHANGE_RATE`, `CellPhysics.hlsl`), quelle que soit sa masse thermique et qu'elle
  touche l'air ou non. L'ambiante agit comme un thermostat infini, commun à tout le monde : des
  états qui demandent des températures opposées ne coexistent pas longtemps. À 20 °C la lave
  finit en pierre et la glace fond ; à −30 °C la glace tient mais l'eau gèle partout ; à 160 °C la
  lave reste liquide mais l'eau bout. Il faudrait que l'échange avec l'ambiance ne se fasse qu'aux
  surfaces exposées et dépende de la masse thermique, que l'air porte une température qui circule
  au lieu d'être fixée, et des sources locales de chaleur ou de froid (zone volcanique, glacier).
- **Corps rigides enfouis** — voir section 5 : un corps entièrement noyé dans un milieu compact ne
  déplace rien. Il faudrait un champ à longue portée.
- **Pas de particules** — Chentanez & Müller basculent en particules là où la grille échoue
  (déferlement, cascades). Les matériaux `Spark` et `Steam` existent déjà ; il manque le critère de
  détection pour les faire naître sur les impacts violents.
- **Le vent est appliqué dans le plan horizontal du repère de gravité**, pas dans un repère
  arbitraire.
- **La collision des corps rigides avec le sol** passe par un `BoxCollider` Unity ordinaire ; la
  cendre ne les porte que par la force de réaction, elle n'est pas un collider.
- **La présentation à l'écran** est le seul point de contact avec le pipeline de rendu
  (`SimPresentFeature`). En changer de nouveau ne demanderait de réécrire que ce fichier. Deux
  détails s'y sont révélés à l'usage : la passe doit être planifiée **avant** l'interface (URP dessine
  UI Toolkit dans le pipeline, et un blit plein écran placé après repeint par-dessus le HUD), et le
  blit doit être retourné verticalement quand URP rend directement dans le backbuffer, dont l'origine
  n'est pas celle d'une `RenderTexture`. Ce retournement est une case à cocher sur la feature.
- **Corps entièrement enfouis**, particules, vent en repère absolu : voir ci-dessus.
- La version **2D** d'origine, conforme à l'énoncé littéral du TP (« soit un pixel de sable »), est
  conservée dans `Legacy2D~/` avec son propre rapport de vérification.

---

## 12. Le monde 2D

Une coupe de rivage en profil : un volcan de pierre dont le cratère est alimenté en lave, une plage
qui descend dans la mer, un poteau qui brûle, un bloc de glace qui flotte. Même HUD, mêmes
matériaux, mêmes touches qu'en 3D ; la molette zoome **vers le curseur**, le clic milieu (ou
Alt + clic gauche) fait glisser la vue, `F` recadre.

### Une seule physique pour deux mondes

Tout ce qui décide de ce qui se passe **entre deux cellules** — densité et traînée, humidité,
chaleur, changements d'état, table de réactions — a été sorti des règles 3D dans
`CellPhysics.hlsl`. Les règles de bloc 3D (`MaterialRules.hlsl`, 2×2×2) et 2D
(`MaterialRules2D.hlsl`, 2×2) n'en sont que deux assemblages : les deux mondes ne peuvent pas
diverger, il n'existe qu'une copie de la chimie. Le refactoring a été validé par la batterie 3D,
inchangée et entièrement au vert.

### `Sand2D.compute` (12 kernels) et `Render2D.compute` (1)

Le même ordonnanceur qu'en 3D, une dimension en moins : chunks 16×16 (8×8 threads, un bloc 2×2
chacun), liste des chunks réveillés compactée sur GPU puis `DispatchIndirect`, pression de Jacobi
une fois par image, recensement asynchrone, préchauffage des pipelines au chargement. L'ordre des
phases fait alterner le décalage vertical **à chaque pas** — (0,0), (1,1), (1,0), (0,1) — si bien
qu'un grain en chute est toujours dans la moitié haute de son bloc et tombe d'une cellule par pas.

| kernel | rôle |
|---|---|
| `KSimulate2D` | le pas de Margolus 2D |
| `KFlow2D` | passes supplémentaires d'écoulement latéral (voir ci-dessous) |
| `KPaint2D` | pinceau en **capsule** du point précédent au point courant |
| `KPressure2D` / `KPressureSync2D` / `KClearPressure2D` | pression, et sa remise à zéro sur « Effacer » |
| `KClear2D`, `KClearActivity2D`, `KMark2D`, `KCompact2D`, `KCensus2D`, `KResetStats2D` | ordonnanceur et recensement |
| `KRender2D` | rendu, un thread par pixel d'écran |

### Ce que le monde 2D a révélé

- **L'eau s'étalait comme du miel.** Dans un bloc de Margolus, l'eau ne bouge qu'à sa surface libre,
  d'une cellule, et seulement quand la phase l'apparie au bon voisin : un tas d'eau mettait une
  minute de jeu à s'aplanir (diffusion, en L²). Deux corrections : un **élan** — deux bits de
  drapeau, « en course » et sa direction ; une cellule qui coule continue dans le même sens et ne
  s'arrête qu'en butant — et quatre passes `KFlow2D` par pas, une par alignement de bloc. Une flaque
  s'étale maintenant jusqu'aux deux parois en ~200 pas et est plate en ~400.
- **Des chunks s'endormaient en plein mouvement — en 3D aussi.** Un chunk dormait après trois pas
  sans changement, alors que la plupart des règles sont des tirages au sort : un grain qui coule
  dans l'eau (9 % par pas) se figeait à mi-hauteur, une coulée de lave arrêtée restait en fusion
  pour toujours. Les règles signalent désormais tout événement **possible**, tiré ou non
  (`CellSettled`), et un chunk reste éveillé tant qu'il en reste. Corollaire assumé : le sable
  humide ne glisse plus du tout (cohésion capillaire), ses parois tiennent pour de vrai.
- **L'impact comptait les déplacements latéraux comme des chutes** : de l'eau qui avait coulé de
  côté « atterrissait » et rebondissait. Seule l'arrivée dans une cellule basse compte.
- **Le CO₂ se dissipait en deux secondes.** Il s'attarde désormais (le nuage du lac Nyos est resté
  deux jours dans sa vallée).

### Rendu

Un thread par pixel d'écran retrouve la cellule sous lui par la transformation de vue, puis :
soleil en haut à gauche avec une courte marche d'ombre dans la grille, occlusion ambiante des huit
voisins, liseré éclairé sur les surfaces ouvertes au ciel, liquides assombris avec la profondeur et
surface lissée (une cellule isolée devient une goutte, un bord devient un ménisque), gaz
translucides aux bords doux, émission HDR pour le bloom, décor nocturne avec un volcan lointain.
Même chaîne de post-traitement et même passe de présentation que la 3D (`PresentRegistry`).

### Mesures (RTX 4060 Laptop, grille Medium 512×288, rendu 1440×810)

| | médiane | p95 | pire image | déchets / image |
|---|---|---|---|---|
| 2D, scène chargée | 0,86 ms | 1,00 ms | 1,65 ms | 0 octet |


---

## 13. Audit : rythme, ressources, interactions

### Le monde avançait au rythme de l'image

La simulation faisait un nombre fixe de pas **par image**. Tant que l'image n'était pas plafonnée
(300 à 500 i/s), cela donnait des centaines de pas par seconde ; le plafond à 60 i/s l'a ralentie
d'un facteur 5 à 8, et le monde paraissait « laggy ». Elle avance désormais en **temps réel** :
`pas/s = sous-pas × 60 × échelle de temps` (360 pas/s par défaut), avec une fraction reportée
d'une image à l'autre. Une image longue n'est rattrapée que sur 0,1 s et trois images de pas au
plus : un accroc ralentit brièvement le monde au lieu de nourrir une spirale d'images de plus en
plus longues. Les assets de réglages, qui gardaient d'anciennes valeurs par-dessus celles du code
(le 2D tournait encore à 120 pas/s, le pinceau 3D peignait de l'obsidienne), ont été régénérés.

### Ressources : ce qui n'était ni vidé ni détruit

- **Fuite détectée par Unity** (« Persistent allocates 164 individual allocations ») : les tests
  créaient simulations et rendus sans jamais les arrêter. Chaque objet de test passe maintenant par
  `Teardown` (Shutdown, puis destruction), les RenderTexture sont détruites et non seulement
  libérées ; le détecteur est muet.
- **Les réglages du projet étaient modifiés en jeu** : pause, pinceau, curseurs s'écrivaient dans
  l'asset. Le jeu travaille sur une **copie**, détruite à l'arrêt.
- **Le plafond d'images restait posé** après la scène (il est global) : il est restauré à l'arrêt.
- **La passe de présentation s'exécutait pour toutes les caméras**, vue Scene et aperçus compris :
  limitée aux caméras de jeu.
- **Les rochers survivaient à « Effacer »** et gardaient leur emplacement GPU ; le collider du sol
  n'était jamais détruit : les deux sont détruits avec le monde / le composant.
- **Les émetteurs s'accumulaient sans limite** : plafonnés à 32, le plus ancien laisse sa place.
- **Le HUD pouvait se lier deux fois au même arbre** (désactivation / réactivation) : chaque bouton
  se déclenchait deux fois — Pause ne faisait plus rien. Un arbre n'est lié qu'une fois.
- **Un renderer initialisé deux fois** perdait sa chaîne de bloom : il s'arrête d'abord.
- **« Effacer » ne remettait pas tout à zéro.** La pression du monde effacé survivait (un pas
  isolé en pause poussait l'eau neuve avec les pressions de l'ancienne) ; après un changement de
  grille, le recensement 3D reprenait au milieu d'un passage, sur un buffer jamais initialisé ; le
  HUD gardait les comptes de l'ancien monde ; le nombre de corps restait posé sur le shader (un
  asset partagé d'une scène à l'autre). Tout est remis à zéro, et un test efface un monde chargé
  puis relit chaque buffer : cellules, deux buffers de pression, réveils, occupation, recensement.

### Chaque interaction vérifiée

Deux nouvelles batteries :

- **Chaque matériau**, peint seul dans une pièce à sa température (−10 °C pour la glace et la
  neige), reste lui-même — en 2D **et** en 3D.
- **Chaque réaction de la table (52)** a lieu : les deux matériaux en contact, comparés aux deux
  seuls ; un produit ne compte que si le contact en fait **plus** que les témoins (ou consomme un
  réactif plus vite).

Elles ont trouvé trois vrais défauts :

- **Le sol et les bords du monde étaient un puits de froid infini** : des cellules jamais mises à
  jour, à température ambiante, mêlées à la moyenne thermique. Le fer en fusion posé au sol était
  acier à 98 % en un tiers de seconde. Ils sont désormais marqués « bord » et isolent.
- **Les produits héritaient de la mauvaise température** : la vapeur condensée sur une pierre
  froide naissait à 220 °C et rebouillait aussitôt ; la glace fondue par la lave naissait à −32 °C et
  regelait. Une réaction peut maintenant fixer la température de ses produits.
- **Sel + glace donnait de l'eau pure à −14 °C**, qui regelait : c'est de la **saumure** des deux
  côtés.

### L'eau au repos ne bougeait jamais vraiment

Un bassin stabilisé, sans rien d'autre autour, continuait de « grouiller » : la dernière couche
d'un bassin est rarement complète, et ses quelques cellules isolées recevaient un déplacement
latéral à chaque pas — elles erraient sans fin à la surface (6,8 % de l'eau libre changeait toutes
les dix images). Déplacer une telle cellule sur une surface plate ne change rien au niveau de
l'eau ; or une vraie pente a la même allure **en surface**. La différence se lit plus bas : à un
niveau donné, la pression hydrostatique mesure la hauteur d'eau au-dessus, lissée sur quelques
cellules.

Deux premières versions ont échoué, et la raison compte :

- **Comparer les deux colonnes voisines du bloc.** Cette différence *est* la pente (~0,1 pour une
  cellule de dénivelé sur dix colonnes) : un seuil dessus devient une **pente critique**, et les
  pentes douces gelaient. Une eau versée en un point se figeait en **dôme de neuf cellules**, ses
  courbes de niveau dessinant des bandes à la surface.
- **Une seule grande base (±8 cellules).** Une onde de surface aussi longue que la base paraît
  plate, et une onde plus courte paraît pencher **dans le mauvais sens** : l'eau la remontait,
  l'onde grandissait, et le bassin se figeait en ondulations de 8 à 17 cellules — les mêmes bandes,
  plus fines.

Ce qui fonctionne : **toutes les bases à la fois**, chaque différence divisée par sa longueur,
la moyenne sur R = 1..32 de (p(−R) − p(+R+1)) / (2R+1). Sa réponse à une onde de n'importe quelle longueur est une
somme partielle de la série de Fourier d'un créneau, **positive pour toute longueur d'onde** :
aucune onde n'est lue à l'envers, et pour une pente uniforme chaque terme vaut la pente. La cellule
isolée, elle, se trouve entre les points comparés et s'annule. Sur une surface plate, l'eau ne se
déplace plus au hasard mais **uniquement vers l'aval**, avec une probabilité qui croît avec la pente
au-delà d'un seuil (`FlatDrive`, `CellPhysics.hlsl`). Toute pente critique laisse des terrasses sur
un bassin assez large (à 1/50, le bassin de 224 cellules gardait quatre marches, autant de bandes) ;
or ce seuil est imposé par le **bruit** de l'estimation, qui vient des bases courtes. La série va donc
jusqu'à 32 termes (quatre fois moins bruitée que 8), et le seuil vaut 1/200 plus le bruit des termes
réellement sommés : strict près d'une rive, où la série est courte, doux en eau libre. Les chutes par-dessus un
bord, les gaz lourds (sans champ de pression) et le vent ne sont pas concernés.

Mesuré par `VerifyStillPool` : un bassin au repos ne change plus du tout (0,00 % en 2D et en 3D),
**100 % de sa surface à une cellule du niveau** ; de l'eau versée en un seul point s'étale à plat
(100 % en 2D et en 3D). Sur la scène de départ, l'eau libre passe de 6,8 % à environ 1 % de
cellules changées par dix images, l'essentiel étant l'eau qui finit de s'étaler, sans bandes, même
sur la grille 224³. Reste un semis de cellules isolées : une grille ne contient que des
cellules entières, la dernière couche d'un bassin de niveau est donc partielle.

### Décors

2D : un ciel de nuit dégradé vers un horizon chaud, des étoiles qui scintillent, une lune, une
chaîne lointaine, un volcan aux flancs concaves avec un cratère rougeoyant et un panache qui monte
et se mélange, des collines proches, des braises qui s'élèvent du cratère, une brume au ras du sol
— chaque plan à sa profondeur, en **parallaxe** quand on déplace ou zoome la vue. 3D : étoiles,
lune, lointain sombre et une bande chaude à l'horizon.
