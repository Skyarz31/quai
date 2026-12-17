# PERF

Chaque chiffre est mesuré, jamais estimé. Mesurer avant d'optimiser.

## Cibles et mesures (Phase 1, build Release, .exe autonome)

| Mesure | Cible | Dernière mesure | Statut |
|---|---|---|---|
| Démarrage jusqu'à la fenêtre utilisable | < 300 ms | **≈ 560–650 ms** (processus → `Loaded`, démarrage à chaud du disque) | ❌ non atteint |
| Affichage initial, dossier de 10 000 fichiers | < 100 ms | **≈ 115–140 ms** (1re lignes), 120–145 ms complet | ⚠️ proche |
| Dossier de 100 000 fichiers | — | 1res lignes ≈ 115–160 ms, liste triée complète ≈ 170–210 ms | ✅ réactif |
| RAM au repos, petit dossier | < 80 Mo | **≈ 100 Mo** privés / ≈ 147 Mo working set (5 s après ouverture) | ❌ non atteint |
| RAM, dossier de 100 000 fichiers | — | ≈ 137–154 Mo privés | — |
| Défilement 100 000 fichiers | 60 fps | non mesuré (liste virtualisée, lignes recyclées) | ⏳ à mesurer |

Date : 2026-12-17. Machine : Windows 11 Home (10.0.26300), disque SSD, .NET 8 (WPF), 5 mesures par cas, valeurs min–max.

## Lecture honnête

- Le **coût dominant au démarrage est le runtime WPF/.NET lui-même** (chargement de `PresentationFramework`, rendu DirectX), pas le code de Quai. Les 300 ms ne sont pas tenables avec WPF sans lancer un processus résident, ce que le brief interdit (pas de préchargement au démarrage de Windows par défaut).
- La RAM de base d'une fenêtre WPF vide est ≈ 90–100 Mo ; la cible de 80 Mo suppose une pile native (Rust/Tauri ou C++/Win32) — c'est le compromis assumé dans `ARCHITECTURE.md` (stack identique à Terminus, rien de plus à maintenir).
- Pistes si ces deux cibles deviennent prioritaires : (1) service au démarrage de Windows déjà prévu en option (fenêtre cachée → ouverture instantanée), (2) NativeAOT impossible avec WPF, (3) réécriture de l'UI en Win32/Direct2D ou Tauri 2 (gros chantier, Phase 5).
- Variantes de publication testées : autonome non compressé (216 Mo, RAM ≈ 110 Mo), autonome compressé (84 Mo, **RAM ≈ 245 Mo** : à éviter), dépendant du framework (24 Mo, RAM ≈ 98 Mo, nécessite le runtime .NET 8 Desktop).

## Méthode

- `Quai.exe --bench <dossier> [--out fichier]` : ouvre le dossier, attend 5 s, écrit `items`, `window_loaded_ms`, `first_paint_ms`, `complete_ms`, mémoire, puis quitte.
- Jeux de test : 10 000 et 100 000 fichiers vides générés par script.
- Démarrage : `Stopwatch` lancé au début de `App` jusqu'à `MainWindow.Loaded` (n'inclut pas les ≈ 50–100 ms de l'amorçage du runtime avant `Main`).
- `--shellmenu <chemin>` mesure la construction du menu natif (≈ 470–640 ms au premier appel, hors thread d'interface : le menu Quai s'affiche sans attendre).
