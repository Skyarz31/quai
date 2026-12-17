# ARCHITECTURE

## Choix de stack

Terminus est une application **native .NET 8 / WPF** (`net8.0-windows10.0.17763.0`, x64), publiée en exécutable unique autonome. Ce n'est ni Electron ni un équivalent lourd : **Quai garde la même stack**, ce qui permet aussi de recopier tels quels `Skin.cs` et `Skin.xaml` (voir `DESIGN.md`).

- **Pourquoi WPF et pas Tauri ?** Les tokens de Terminus sont déjà écrits en XAML et en C#, et les API shell (menu contextuel natif, icônes, corbeille, `IFileOperation`, journal USN) sont toutes du Win32/COM, mieux servies par .NET (P/Invoke, `ComImport`) que par un pont Rust → webview.
- **Pas de WebView** : aucun processus de rendu supplémentaire, donc moins de RAM et pas de latence de pont.
- **Risques perf connus** : le démarrage à froid de WPF et la RAM de base (≈ 50 – 70 Mo) sont proches des cibles (< 300 ms, < 80 Mo). Contre-mesures : publication **ReadyToRun**, pas de WinForms (Terminus l'embarque seulement pour `NotifyIcon` : à éviter ici ou à charger en différé), `TieredPGO` désactivé si mesuré inutile, fenêtre affichée avant tout chargement de données. Chaque contre-mesure est mesurée avant adoption et consignée dans `docs/PERF.md`. Si WPF ne tient pas les cibles malgré cela, on l'écrira noir sur blanc dans `PERF.md` plutôt que de maquiller les chiffres.

## Structure prévue

Même découpage que Terminus, pour que l'on s'y retrouve :

```
src/Quai/
  Core/        logique pure, sans UI ni I/O (tri, motifs de renommage, résolution de conflits, formatage)
  Native/      P/Invoke et COM (shell, corbeille, IFileOperation, USN, icônes)
  Services/    énumération de dossiers, cache d'icônes/miniatures, file d'opérations, index de recherche
  ViewModels/  état des onglets, volets, sélection, file d'opérations
  Views/       Skin.cs, fenêtres, listes, menus
  Resources/   Skin.xaml, chaînes
tests/Quai.Tests/
docs/
```

## Principes

- Tout accès disque est asynchrone, par lots, annulable (`CancellationToken`) ; le thread UI ne fait que du rendu.
- Liste virtualisée (`VirtualizingPanel`, mode `Recycling`), comme Terminus.
- Les opérations de fichiers passent par une **file** unique (progression, pause, annulation, conflits) et écrivent un journal d'annulation (`Ctrl+Z`).
- Suppression : corbeille par défaut (`IFileOperation` avec `FOF_ALLOWUNDO`) ; suppression définitive uniquement après confirmation explicite.
- Menu contextuel natif Windows : via `IContextMenu` / `IShellFolder`, chargé en différé après l'affichage du menu Quai pour ne jamais retarder le clic droit.
- Aucune télémétrie, aucun accès réseau.
- Pas de modification du système ou du registre en dehors d'une fonction réversible et documentée (Phase 4).

## Dépendances (une ligne de justification chacune)

À remplir au fil de l'ajout. Candidats, **non encore ajoutés** :

| Bibliothèque | Licence | Justification |
|---|---|---|
| `WPF-UI` 4.x | MIT | Contrôles Windows 11, déjà utilisée et surchargée par Terminus : on reprend la même base visuelle. |
| `Microsoft.Data.Sqlite` | MIT | Cache des tailles de dossiers, étiquettes de couleur et favoris (Phase 2). |

## Décisions ambiguës

Choix retenu = le plus simple et le plus rapide ; noté ici.

| Décision | Choix | Pourquoi |
|---|---|---|
| Nom du projet | **Quai** | Court, dans l'esprit de « Terminus » (le quai d'une gare). |
| Stack | .NET 8 + WPF | Voir ci-dessus. |
| Durées d'animation | ≤ 150 ms partout | Le brief l'exige (Terminus va jusqu'à 300 ms). |
| Visibilité du dépôt | Privé | Par défaut, modifiable à tout moment. |
