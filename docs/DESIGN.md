# DESIGN — source de vérité visuelle

Extrait de **Terminus** (`Desktop/Projets/Terminus`, fichiers `Views/Skin.cs`, `Resources/Skin.xaml`, `Views/MainWindow.xaml`, `Views/RowView.cs`, `Views/ProcessesPage.xaml(.cs)`, `Views/ContextMenuBuilder.cs`, `Views/Badges.cs`). Les valeurs ci-dessous sont **exactes**. Quand une valeur est dérivée pour un composant qui n'existe pas dans Terminus, elle est marquée **(dérivé)**. On n'invente pas de nouvelle identité.

## Ton général

Épuré et feutré, inspiré d'Apple. Fonds unis (pas de Mica, pas d'acrylique), cartes aux grands arrondis, **un seul accent** (avec un second ton pour les dégradés), filets très fins et discrets, contrôles segmentés, survols en voile translucide, police système « Segoe UI Variable ». Thème sombre en priorité, clair en option. Palette par défaut : « Vice » (bleu `#395FCE` et rose `#FF8395`) ; palette « Classique » (bleu seul) en alternative. Réglage : thème Système (suit Windows) / Clair / Sombre.

## Palettes

Chaque palette a 18 rôles. Sombre par défaut = **Vice nuit**, clair par défaut = **Vice jour**.

| Rôle | Vice nuit (sombre) | Vice jour (clair) | Minuit (sombre classique) | Neige (clair classique) |
|---|---|---|---|---|
| Bg (fond fenêtre) | `#0D1128` | `#F6F8FF` | `#1C1C1E` | `#F6F6F9` |
| Panel (rail, en-têtes, barres) | `#141A3D` | `#ECF0FC` | `#252527` | `#ECECF1` |
| Raised (cartes, menus, champs) | `#1B2350` | `#FFFFFF` | `#2C2C2E` | `#FFFFFF` |
| Hover (pistes, survol plein) | `#28336B` | `#E3E9FA` | `#3A3A3C` | `#E5E5EB` |
| Line (filet) | `#2A3466` | `#DDE3F5` | `#38383B` | `#E0E0E7` |
| LineStrong (bordure de fenêtre, menus) | `#44509A` | `#C3CCE8` | `#545458` | `#C6C6CE` |
| Text | `#F6F7FF` | `#14193A` | `#F5F5F7` | `#1D1D1F` |
| Muted | `#A9B2DC` | `#566090` | `#9A9AA1` | `#6C6C72` |
| Faint | `#7882B5` | `#8791BA` | `#68686E` | `#9B9BA3` |
| Accent | `#FF8395` | `#395FCE` | `#0A84FF` | `#0071E3` |
| OnAccent | `#2A0A14` | `#FFFFFF` | `#FFFFFF` | `#FFFFFF` |
| Accent2 (fin de dégradé) | `#5B84F0` | `#FF8395` | `#0A84FF` | `#0071E3` |
| Danger | `#FF5A4F` | `#D92D20` | `#FF453A` | `#E5372E` |
| Warn | `#FFD60A` | `#A66F00` | `#FFD60A` | `#B38600` |
| Ok | `#34D399` | `#1F8A4C` | `#30D158` | `#248A3D` |
| Thumb (pastille de segment, bouton de switch) | `#5B67B0` | `#FFFFFF` | `#636366` | `#FFFFFF` |

### Teintes dérivées (calculées à partir de la palette)

| Clé | Définition sombre | Définition claire |
|---|---|---|
| `TSelect` (sélection, survol actif) | Accent, alpha 46 | Accent, alpha 26 |
| `TSection` (bandeau de section) | Accent, alpha 26 | Accent, alpha 16 |
| `TOverlay` (survol de ligne) | Text, alpha 14 | Text, alpha 9 |
| `TAccentGrad` | dégradé horizontal Accent → Accent2 | idem |
| `TWarnSoft` / `TOkSoft` / `TDangerSoft` | Warn 46 / Ok 40 / Danger 34 (alpha) | idem |
| Accent secondaire / tertiaire (survol et pressé d'un bouton accent) | Accent alpha 230 / 190 | idem |
| Fond désactivé, accent désactivé | LineStrong | LineStrong |
| Voile derrière les dialogues | noir alpha 160 | noir alpha 90 |

### Couleurs sémantiques fixes (indépendantes du thème)

| Usage | Valeur |
|---|---|
| Badge critique, fond / texte | `#D13438` alpha 56 / `#E55B5F` |
| Badge prudence, fond / texte | `#E08A00` alpha 56 / `#F0A020` |
| Badge sûr, fond / texte | `#2EA05C` alpha 56 / `#4CC07A` |
| « À vérifier » (violet) barre / teinte | `#B85CE0` / alpha 40 |
| « Protégé / système » (turquoise) barre / teinte | `#30B0C7` / alpha 34 |

Quai réutilise ces trois badges pour les états de fichiers (erreur, avertissement, ok) et le turquoise pour « système / protégé ».

## Typographie

Famille : `Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft JhengHei UI, Malgun Gothic`. Icônes : `Segoe Fluent Icons, Segoe MDL2 Assets` (glyphes dans la barre de titre, les chevrons de menus) et pictos Fluent 24 de WPF-UI pour les menus et boutons.

| Usage | Taille | Graisse |
|---|---|---|
| Titre de page | 24 | SemiBold |
| Valeur de tuile (chiffre clé) | 27 | SemiBold |
| Marque dans le rail (« Terminus ») | 18 | SemiBold |
| Titre de fiche (panneau de détails) | 16 | SemiBold |
| Entrée de navigation, ligne de réglage | 14 | Medium |
| Texte courant (listes, lignes) | 14 (défaut WPF-UI) | Regular |
| Menu contextuel | 13 | Regular (titre du menu : SemiBold) |
| Titre de fenêtre de dialogue | 12.5 | SemiBold, couleur Muted |
| Légende (`Caption`) | 12 | Medium, Muted |
| En-tête de colonne | 12 | SemiBold, Muted (Accent si colonne triée) ; flèche `▲` / `▼` |
| Sous-ligne d'en-tête, texte secondaire de ligne | 10.5 – 11.5 | Regular, Faint (ou Muted dans un menu) |
| Badge | 11 | SemiBold ou Regular |

## Formes, espacements, ombres

| Élément | Valeur |
|---|---|
| Rayon contrôle (WPF-UI `ControlCornerRadius`) | 8 |
| Rayon popup / overlay | 12 |
| Rayon dialogue | 14 (pied : `0,0,14,14`) |
| Rayon carte (`Card`, `Tile`) | 14 |
| Rayon menu contextuel / sous-menu | 10 ; item de menu : 6 |
| Rayon pastille de navigation | 9 ; interrupteur : piste 9, pastille ronde |
| Rayon piste de segment / segment | 10 / 8 |
| Rayon badge, bandeau « à vérifier » | 8 |
| Rayon chevron cliquable | 7 |
| Rayon jauge | 3 (hauteur 5) |
| Bordure de fenêtre | 1 px `LineStrong` |
| Bordure de carte et de champ | 1 px `Line` |
| Séparateur | 1 px `Line`, marge `14,5` |
| Ombre douce (`SoftShadow`) | flou 20, profondeur 2, direction 270°, opacité 0.10, noir (cartes en relief uniquement) |
| Marge de page | `30, 50, 30, 22` (haut 50 : réserve la place des boutons de fenêtre flottants) |
| Largeur du rail latéral | 228 |
| Padding de carte (`Tile`) | `16,13,16,15` |
| Entrée de navigation | hauteur 38, marge `10,1`, contenu `12,0,10,0` |
| Segment | hauteur 28, padding `14,0` ; piste padding 2, marge `0,0,14,6` |
| Champ de recherche | largeur 260, placeholder, bouton d'effacement |
| Ligne de liste | **hauteur min. 30**, filet bas 1 px `Line`, retrait de 22 par niveau, colonne chevron 24, colonne icône 26, icône 18 × 18 |
| Colonnes de données | marge `8,0,8,0` ; en-tête : marge gauche 32 pour le nom |
| En-tête de tableau | fond Panel, padding vertical 6, filet bas, arrondi haut `13,13,0,0` |
| Panneau de détails | largeur 340, marge gauche 14, carte `Tile`, padding `18,16` |
| Menu contextuel | padding vertical 6, item min. hauteur 30, marge `6,0`, contenu `8,0,10,0`, colonne icône 26, sous-menu largeur min. 170 |

## Composants

**Fenêtre principale.** Pas de barre de titre dessinée : le contenu occupe toute la hauteur, et seuls les boutons Réduire / Agrandir / Restaurer / Fermer flottent en haut à droite (style `TerminusWindowOverlay`). Cadre de 1 px `LineStrong` ; en plein écran, marge égale à la bordure de redimensionnement système. `WindowChrome` : `CaptionHeight 40`, `ResizeBorderThickness 6`, `GlassFrameThickness 0`. Taille de départ 1320 × 800, minimum 940 × 540. Fond uni `Bg`, jamais de Mica.

**Fenêtres de dialogue.** Style `TerminusWindow` : mêmes bordures et cadre, mais une barre de titre de 40 px fond `Panel` avec le titre centré (12.5, SemiBold, Muted) et les boutons à droite.

**Boutons de barre de titre.** 46 × 40, glyphes Segoe Fluent Icons taille 10 (`E921` réduire, `E922` agrandir, `E923` restaurer, `E8BB` fermer), couleur Muted. Survol : fond `TSelect` + glyphe Accent. Pressé : fond Accent + glyphe OnAccent. Fermer au survol : fond Danger + glyphe blanc ; pressé : opacité 0.8.

**Rail de navigation.** Fond `Panel`, filet droit 1 px `Line`, pleine hauteur. En haut : pastille de marque 30 × 30 (rayon 8, dégradé accent) avec une lettre 17 Bold `OnAccent`, puis le nom (18 SemiBold) avec marge de 11. Entrées : pastille arrondie (rayon 9, hauteur 38). Survol : voile `TOverlay`. Sélectionnée : fond `TSelect`, texte Accent. En bas : interrupteur « Mode expert » (piste 32 × 18, pastille 12 × 12, Accent quand actif), puis « À propos ».

**Liste / tableau.** Une carte arrondie (rayon 14) contient l'en-tête de colonnes et une `ListBox` virtualisée (`Recycling`), sélection étendue. Lignes à filet bas fin ; survol = voile `TOverlay` en surimpression ; sélection = voile `TSelect`. Une section se distingue par `TSection` et se colle en haut pendant le défilement (fond `Raised`, filet bas). Le tri se fait au clic sur l'en-tête (texte Accent + `▲`/`▼`). Les colonnes sont construites en code pour correspondre exactement à l'en-tête. Cellules « chaleur » : fond teinté jaune → orange → rouge selon la charge. Un fin liseré coloré à gauche d'une ligne signale un état (violet : à vérifier ; turquoise : protégé).

**Menu clic droit.** Fond `Raised`, bordure 1 px `LineStrong`, rayon 10, padding vertical 6, **pas d'ombre** (`HasDropShadow False`). En-tête de menu : icône 24 × 24 + titre SemiBold 13 + sous-ligne 11.5 Muted, suivi d'un séparateur. Items : icône Fluent 24 (colonne de 26), hauteur 30, rayon 6, marge `6,0`. Survol (`IsHighlighted`) : **fond Accent plein + texte OnAccent** (≠ du voile des listes). Désactivé : texte Faint, icône à 45 %. Coche d'état : suffixe `  ✓` sur l'item. Chevron de sous-menu : glyphe `E76C` taille 10. Les actions rares n'apparaissent qu'en mode expert.

**Boutons.** Standard : boutons WPF-UI (`ui:Button`) habillés par la palette (fond `Raised`, bordure `Line`, rayon 8, icône Fluent 24 à gauche du texte). Primaire : fond Accent, texte OnAccent. Danger : `Appearance="Danger"`. **Bouton discret (`QuietButton`)** pour une action en bout de ligne : texte Muted, rayon 8, au survol fond `TDangerSoft` + texte Danger ; n'apparaît que lorsque la souris est sur la ligne ou qu'il a le focus.

**Contrôle segmenté.** Piste fond `Hover` (rayon 10, padding 2) ; segments hauteur 28, rayon 8, texte Muted Medium. Survol : texte Text. Actif : fond `Thumb`, texte Text SemiBold.

**Champ de recherche.** `ui:TextBox`, largeur 260, placeholder, croix d'effacement ; bordure `Line`, focus : bordure Accent. Barre d'outils en `WrapPanel`, éléments espacés de 14 px entre groupes et 6 px sous chaque ligne.

**Scrollbars.** Barre fine du thème WPF-UI, qui se superpose au contenu (aucune largeur réservée dans les listes). Aucun style maison : les couleurs viennent des clés de thème surchargées (`ControlStrongFillColorDefault` = Muted, désactivé = Faint).

**Tooltips.** Info-bulle WPF-UI, police système (surcharge globale de `TextElement`, `TextBlock`, `ContextMenu`, `MenuItem`, `ToolTip`) ; pas de style maison, couleurs héritées des clés de thème surchargées (fond `Raised`, bordure `Line`, texte Text). Une info-bulle explique le « pourquoi » (ex. badge « à vérifier »).

**Badges.** Pilule de rayon 8, padding `8,1,8,2`, texte 11 ; couleurs : voir *Couleurs sémantiques*.

**Cartes et tuiles.** `Card` : fond `Raised`, bordure 1 px `Line`, rayon 14. `Tile` : idem + padding `16,13,16,15`. `TileShadow` : ajoute l'ombre douce. **Jauge** : hauteur 5, rayon 3, piste `Hover`, remplissage en dégradé accent.

**Mini-graphique (sparkline).** Hauteur 54 dans une carte, légende 12 en dessous (couleur de trait non relevée : à vérifier dans `Views/Sparkline.cs` si on en a besoin).

## Animations

Terminus : fondus et zooms doux, `QuinticEase` / `CubicEase` `EaseOut`.

| Animation | Durée Terminus | Valeur **retenue pour Quai** |
|---|---|---|
| Apparition de page, de carte (fondu 0 → 1, glissement de 6 px) | 180 – 260 ms | **≤ 150 ms** |
| Réduction en barre des tâches (zoom 1 → 0.9 + fondu, `CubicEase` `EaseIn`) | 160 ms | 150 ms |
| Agrandir / restaurer (zoom de 0.94 → 1 + fondu) | 280 ms | 150 ms |
| Rotation du chevron (clic isolé, `CubicEase` `EaseOut`) | 60 – 180 ms, adaptée à la cadence des clics, aucune sous 110 ms | 60 – 150 ms, mêmes règles |
| Délai du menu contextuel (survol d'un sous-menu) | 120 ms | 120 ms |

Règles : **aucune animation ne bloque l'interface ni la liste** ; l'animation s'adapte à la cadence de l'utilisateur et jamais l'inverse. Quai plafonne toutes les durées à 150 ms (le brief l'exige) et supprime toutes les animations si Windows indique « réduire les animations » (`SystemParameters.ClientAreaAnimation` à `false`).

## Composants absents de Terminus, dérivés dans le même langage

Tous **(dérivé)**. On n'ajoute aucune couleur, aucun rayon ni aucune ombre en dehors des valeurs ci-dessus.

| Composant | Dérivation |
|---|---|
| **Barre d'onglets** | Fond `Panel`, hauteur 40 (même que la barre de titre de Terminus). Onglet = pastille de rayon 9 (comme la navigation), hauteur 30, marge `2,0`. Survol : `TOverlay`. Actif : fond `Raised` + bordure 1 px `Line` + texte Text SemiBold (comme le segment actif, qui prend `Thumb`). Bouton « × » 18 × 18 rayon 6, visible au survol, survol `TDangerSoft` + Danger (comme `QuietButton`). Bouton « + » 30 × 30, glyphe `E710`. Réordonnancement : glisser l'onglet ; indicateur = filet Accent de 2 px. Les boutons de fenêtre flottent à droite, la zone de glisser de la barre reste libre. |
| **Fil d'Ariane** | Champ `Raised`, hauteur 34, rayon 8, bordure 1 px `Line`. Segments = pastilles de rayon 6 (survol `TOverlay`), séparés par un chevron fin (la flèche de `RowView` : `M 0,0 L 5,5 L 0,10`, trait 1.9, Muted). Au clic dans l'espace libre (ou `Ctrl+L` / `Alt+D`) : devient un champ texte, bordure Accent. Autocomplétion = menu contextuel du style Terminus. |
| **Arborescence latérale** | Dans le rail (largeur 228, fond `Panel`). Sections « Favoris » / « Lecteurs » avec légende 12 Medium Muted, marge `22,…`. Entrées comme celles de navigation (hauteur 32 au lieu de 38 pour tenir plus de lignes, rayon 9). Retrait 14 par niveau, chevron identique à celui de `RowView` (rotation 0° → 90°). Glisser-déposer : filet Accent 2 px entre deux favoris, ou fond `TSelect` sur un dossier cible. Jauge d'espace disque : composant `Gauge` (hauteur 5) sous le nom du lecteur, devient Danger au-delà de 90 %. |
| **Volet d'aperçu** | Carte `Tile` à droite, largeur 340 (comme le panneau de détails), padding `18,16`. Titre 16 SemiBold, sous-titre Muted. Champs sous forme de grille 96 / `*`. L'image est dessinée dans une carte de rayon 10. |
| **Double volet (dual-pane)** | Deux cartes `Card` côte à côte, séparées par 14 px de fond `Bg`. Le volet actif a une bordure 1 px Accent (au lieu de `Line`). |
| **Vues Liste / Icônes** | Mêmes lignes et même voile de survol / sélection. Vue Icônes : cases de 96 × 96 (rayon 10), vignette 48, nom centré sur 2 lignes (12), sélection = fond `TSelect` + bordure 1 px Accent. |
| **Rectangle de sélection** | Fond `TSelect`, bordure 1 px Accent, pas d'arrondi. |
| **Étiquettes de couleur** | 7 pastilles de 10 × 10 : rouge `Danger`, orange `#E08A00`, jaune `Warn`, vert `Ok`, bleu `Accent`/`#395FCE`, violet `#B85CE0`, gris `Faint`. Les couleurs viennent de la palette de Terminus (aucune nouvelle teinte). Affichées dans la colonne Nom, avant l'icône, et sous forme de filtre dans le segment du haut. |
| **Palette de commandes (`Ctrl+K`)** | Dialogue centré, largeur 560, fond `Raised`, bordure 1 px `LineStrong`, rayon 14 ; champ en haut (hauteur 44, sans bordure, texte 14), filet `Line`, liste de résultats (lignes de 34, survol `TOverlay`, sélection `TSelect`) ; raccourci à droite en `Faint`. Voile `Smoke` derrière (alpha 160 / 90). |
| **File d'opérations** | Carte `Tile` flottante en bas à droite (largeur 340, marge 22) : titre 14 SemiBold, `Gauge` de 5 px avec dégradé accent, vitesse et temps restant en 12 Muted, boutons discrets Pause / Annuler. En cas d'échec : badge `Danger`. |
| **Dialogue de conflit** | Fenêtre de style `TerminusWindow` : deux lignes (source / destination) avec icône, taille, date ; boutons « Remplacer », « Ignorer », « Renommer » + case « Appliquer à tous ». Bouton primaire = Accent. Jamais d'option qui supprime sans le dire. |
| **Dialogue de suppression définitive** | Dérivé de `ConfirmKillWindow` (non relu en détail) : titre, nom des éléments, bouton `Danger`, bouton secondaire par défaut (focus sur « Annuler »). Jamais de case « ne plus demander ». |
| **Barre d'état** | Bas de fenêtre, hauteur 28, fond `Panel`, filet haut `Line`, texte 12 Muted : « 12 éléments · 3 sélectionnés · 4,2 Mo ». |
| **Densité** | Confortable (défaut) = ligne de 30 comme Terminus. Compact **(dérivé)** = ligne de 26, icône 16, texte 13. |

## Règles d'application

1. Toute couleur vient d'une clé `T…` (`TBg`, `TPanel`, `TRaised`, `THover`, `TLine`, `TLineStrong`, `TText`, `TMuted`, `TFaint`, `TAccent`, `TOnAccent`, `TAccent2`, `TDanger`, `TWarn`, `TOk`, `TThumb`, `TSelect`, `TSection`, `TOverlay`, `TWarnSoft`, `TOkSoft`, `TDangerSoft`, `TAccentGrad`). Aucune couleur n'est écrite en dur dans un écran.
2. Un seul accent visible à la fois. Le second ton (`Accent2`) ne sert que dans les dégradés (logo, jauges).
3. Les couleurs de WPF-UI sont **surchargées une par une** pour que tous ses contrôles suivent la palette (voir `Skin.Apply` dans Terminus, 150 lignes : fonds, filets, textes, états, formes). Quai reprend le même mécanisme.
4. Survol de liste = voile ; survol de menu = fond Accent plein ; survol destructeur = `TDangerSoft` + texte Danger.
5. Rien d'autre que du texte, des icônes Fluent et des filets : pas d'ombres lourdes, pas de dégradés hors logo et jauges.


## Thèmes de Quai (v0.2)

Quatre choix, dans Réglages → Apparence :

| Thème | Palette | Description |
|---|---|---|
| **Vice City** | Vice nuit (Terminus) | Nuit bleu-violet, accent rose `#FF8395`. C'est l'identité de Terminus. |
| **Système** | Sombre ou Clair | Suit le thème d'applications de Windows en direct. |
| **Clair** | Neige | Gris très clair neutre, accent bleu `#0071E3`. Aucune teinte Vice City. |
| **Sombre** | Minuit | Un vrai mode sombre : gris/noir neutres (`#1C1C1E`), accent bleu `#0A84FF`. **Pas** un Vice City assombri. |

La palette « Vice jour » de Terminus n'est plus proposée (remplacée par Clair).
