# Cahier des charges — Quai

Explorateur de fichiers pour Windows 10/11 qui remplace l'Explorateur Windows : plus rapide, plus beau, plus utile, sans le superflu. Projet personnel : pas de télémétrie, pas de compte, pas de pub, 100 % gratuit.

Travail par phases. À la fin de chaque phase : l'app compile, se lance, est testée, résumé en 5 lignes max, puis phase suivante.

## 0. Avant d'écrire du code

1. Lire le projet Terminus (`~/Desktop/Projets/Terminus`) et extraire : stack technique, design tokens (palette, typographies, rayons, ombres, espacements, densité), composants récurrents (barre de titre, liste, menu clic droit, boutons, recherche, scrollbars, tooltips, animations), ton visuel. Résultat dans `docs/DESIGN.md` : seule source de vérité visuelle, valeurs exactes de Terminus, pas de nouvelle identité. Composants absents de Terminus (arborescence, onglets, aperçu, fil d'Ariane) : dérivés dans le même langage.
2. Choix de stack : garder celle de Terminus si native/légère. Si Electron ou équivalent lourd : Tauri 2 (Rust + UI web avec les mêmes tokens CSS) ou stack native équivalente. Justification en 3 lignes dans `docs/ARCHITECTURE.md`.
3. Nom court dans l'esprit de « Terminus » : **Quai**.

## 1. Reproches faits à l'Explorateur Windows (par priorité)

1. Lenteur et lags (ouverture de dossier, fermeture, clic droit, renommage, fuites mémoire, plantages).
2. Fonctions manquantes : dual-pane, taille des dossiers, renommage en masse, aperçu, étiquettes de couleur, onglets rapides, raccourcis avancés.
3. Recherche cassée ou lente (référence : Everything).
4. Encombrement : recommandations, Copilot, boutons partout, trop de clics pour renommer / nouveau dossier.
5. Alternatives et défauts : Files (lent, lourd), OneCommander (contrôles nombreux, navigation déroutante), Directory Opus / Total Commander (payants ou laids, courbe d'apprentissage), outils gratuits (datés ou complexes).

Positionnement : aussi rapide que Directory Opus, aussi beau et simple que Files/OneCommander, gratuit, sans courbe d'apprentissage.

## 2. Principes non négociables

- **Performance d'abord** (mesures dans `docs/PERF.md`) : démarrage à froid < 300 ms, dossier de 10 000 fichiers < 100 ms pour l'affichage initial, défilement 60 fps, RAM au repos < 80 Mo. Énumération asynchrone par lots, liste virtualisée, icônes/miniatures différées avec cache disque, rien sur le thread UI, annulation au changement de dossier. Pas de préchargement au démarrage de Windows.
- **Simplicité** : rien d'inutile à l'écran. Actions courantes (renommer = F2 ou 1 clic, nouveau dossier, copier, coller, supprimer) en une seule action.
- **Clavier partout** et palette de commandes (`Ctrl+K`).
- **Sûr** : corbeille par défaut, suppression définitive avec confirmation explicite, file d'opérations avec progression, pause/annulation, gestion des conflits (remplacer / ignorer / renommer / appliquer à tous). Jamais de perte de données silencieuse.
- **Fidèle à Terminus** : thème sombre d'abord, clair en option, animations ≤ 150 ms, respect de « réduire les animations » de Windows.

## 3. Phases

### Phase 1 — Socle (MVP utilisable)
- Barre de titre personnalisée style Terminus, fil d'Ariane cliquable et éditable (`Ctrl+L` / `Alt+D`, autocomplétion).
- Arborescence latérale : Accès rapide / Favoris, lecteurs, dossiers utilisateur. Favoris par glisser-déposer.
- Vues Détails, Liste, Icônes/miniatures. Tri et colonnes configurables. Sélection souris + clavier + rectangle.
- Onglets (ouvrir, fermer, réordonner, restaurer), Précédent / Suivant / Parent.
- Copier, couper, coller, glisser-déposer, renommer, supprimer, nouveau dossier/fichier, propriétés. File d'opérations avec progression.
- Ouvrir avec l'application par défaut, « Ouvrir avec ».
- Menu clic droit style Terminus incluant les entrées du menu contextuel natif Windows (via l'API shell), sans lenteur.
- Fichiers cachés, extensions visibles, bascule rapide.

### Phase 2 — Ce que Windows refuse de faire
- Double volet (`F6` / `Ctrl+Shift+D`), onglets par volet, copier/déplacer vers l'autre volet en un geste.
- Taille des dossiers en arrière-plan, non bloquante, avec cache, bouton « calculer » à la demande.
- Renommage en masse : numérotation, date, remplacement, regex, aperçu avant/après, annulation.
- Volet d'aperçu : images, PDF, texte/code coloré, audio/vidéo, archives. Aperçu rapide à la barre d'espace.
- Étiquettes de couleur et favoris par fichier/dossier, filtrables.
- Annuler / Rétablir (`Ctrl+Z` / `Ctrl+Y`) pour déplacement, renommage, corbeille.

### Phase 3 — Recherche instantanée
- Recherche de noms quasi instantanée sur un lecteur NTFS (journal USN / MFT, dans l'esprit d'Everything), fallback sans droits. Filtres type, taille, date, dossier. Recherche à la frappe, tri par pertinence.
- Recherche de contenu optionnelle dans le dossier courant.

### Phase 4 — Remplacer vraiment l'Explorateur
- Gestionnaire par défaut pour l'ouverture de dossiers/lecteurs, `Win+E` si possible, **réversible** : bouton « Rétablir l'Explorateur Windows » + script de désinstallation.
- Ne jamais toucher à `explorer.exe` comme shell (barre des tâches, bureau, Démarrer).
- « Afficher dans le dossier » depuis les autres applis, réseau/SMB, lecteurs amovibles + éjection, OneDrive sans ralentir la liste.
- Fenêtre unique réutilisée, restauration de session.

### Phase 5 — Finitions
- Paramètres simples, thèmes, densité (compact / confortable), raccourcis personnalisables.
- Accessibilité : contrastes, clavier complet, lecteur d'écran, DPI.
- Installeur léger + version portable, mise à jour manuelle.
- Tests : conflits, chemins > 260 caractères, Unicode, noms réservés Windows, jeux de 100 000 fichiers pour valider `docs/PERF.md`.

## 4. Livrables et méthode

- Dépôt propre : `README.md`, `docs/DESIGN.md`, `docs/ARCHITECTURE.md`, `docs/PERF.md`.
- Commits petits et clairs, un par fonctionnalité.
- Pas de dépendance inutile, chacune justifiée en une ligne dans `docs/ARCHITECTURE.md`.
- Mesurer avant d'optimiser, noter les chiffres.
- Décision ambiguë : option la plus simple et rapide, notée dans `docs/ARCHITECTURE.md`.
- Aucune modification système/registre hors fonction réversible et documentée. Jamais d'élévation de droits sans prévenir.
