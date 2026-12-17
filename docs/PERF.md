# PERF

Chaque chiffre est mesuré, jamais estimé. Mesurer avant d'optimiser.

## Cibles et mesures (v0.2.0, build Release)

| Mesure | Cible | Mesuré | Statut |
|---|---|---|---|
| Démarrage jusqu'à la fenêtre utilisable | < 300 ms | **≈ 360 ms** dans le code de Quai (≈ 480 ms depuis la création du processus) | ⚠️ proche, non atteint |
| Idem, exécutable autonome (217 Mo) | < 300 ms | ≈ 345 ms + ≈ 600 ms de chargement du gros fichier = ≈ 1,1 s | ❌ (privilégier la version légère) |
| Dossier de 10 000 fichiers : liste prête | < 100 ms | **≈ 17 ms** | ✅ |
| Dossier de 100 000 fichiers : premières lignes / liste triée complète | — | ≈ 36 ms / ≈ 80 ms | ✅ |
| RAM au repos (working set privé) | < 80 Mo | **≈ 40 Mo** au démarrage, **≈ 3–10 Mo** 2 s plus tard (pages rendues à Windows) | ✅ |
| Octets privés engagés (commit) | — | ≈ 93 Mo (petit dossier), ≈ 126 Mo (100 000 fichiers) | — |
| Défilement 100 000 fichiers | 60 fps | non mesuré (liste virtualisée) | ⏳ |

Date : 2026-12-17. Windows 11 (10.0.26300), SSD, .NET 8. Valeurs médianes de 5 à 7 lancements, fenêtre ouverte sur le 2e écran.

## Ce qui a été fait (v0.1 → v0.2)

| Action | Effet mesuré |
|---|---|
| Échauffement de WPF sur un thread annexe pendant la lecture des réglages | − 65 à − 100 ms |
| Sérialisation JSON générée à la compilation (sans réflexion) | − 30 ms |
| GC non concurrent (un thread de moins) | − quelques Mo |
| `ReadyToRun` | démarrage à froid du JIT évité |
| `SetProcessWorkingSetSize` 2 s après le démarrage et à la réduction de la fenêtre | working set privé ≈ 40 → ≈ 3–10 Mo |
| Rendu matériel conservé (le rendu logiciel testé : −35 Mo de RAM mais +120 ms au démarrage) | non retenu |

## Lecture honnête

- Il reste ≈ 60 ms à gagner dans le code de Quai pour 300 ms ; le reste (≈ 120 ms avant `Main`) est le démarrage du runtime .NET + chargement de WPF, incompressible sans changer de technologie d'interface.
- L'exécutable **autonome** unique (217 Mo) est lent à lancer (≈ + 600 ms : Windows et l'antivirus doivent le lire en entier). L'exécutable **léger** (24 Mo, nécessite le runtime « .NET 8 Desktop » déjà présent sur ce PC) démarre aussi vite qu'un dossier de fichiers. Les deux sont publiés ; la version légère est recommandée.
- Variante autonome compressée testée : 84 Mo mais RAM ≈ 245 Mo : écartée.
- « Working set privé » est ce que le Gestionnaire des tâches affiche dans la colonne Mémoire ; il remonte avec l'usage (miniatures, aperçus).

## Méthode

- `Quai.exe --bench <dossier> [--out fichier]` : ouvre le dossier (fenêtre sur le 2e écran, réglages en lecture seule), attend 5 s, écrit `items`, `window_loaded_ms`, `since_process_start_ms`, `first_paint_ms`, `complete_ms`, `marks` (phases), mémoire, puis quitte.
- Jeux de test : 10 000 et 100 000 fichiers vides générés par script.
- `--shellmenu <chemin>` mesure la construction du menu natif (≈ 470–640 ms au premier appel, hors thread d'interface).
- Recherche : test automatique `Search_100k_entries_is_fast` (< 200 ms pour 50 000 entrées, en pratique quelques ms).
