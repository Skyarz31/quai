# PERF

Chaque chiffre est mesuré, jamais estimé. Mesurer avant d'optimiser.

## Cibles

| Mesure | Cible | Dernière mesure | Date | Machine |
|---|---|---|---|---|
| Démarrage à froid jusqu'à la fenêtre utilisable | < 300 ms | — | — | — |
| Affichage initial d'un dossier de 10 000 fichiers | < 100 ms | — | — | — |
| Défilement d'une liste de 100 000 fichiers | 60 fps | — | — | — |
| RAM au repos (working set privé) | < 80 Mo | — | — | — |

## Méthode (à compléter en Phase 1)

- Démarrage : horloge entre le lancement du processus et le premier rendu de la liste.
- Dossier : `Stopwatch` entre la navigation et l'affichage des premières lignes ; jeu de test généré par script.
- Défilement : compteur de trames WPF (`CompositionTarget.Rendering`).
- RAM : working set privé après 60 s d'inactivité.
