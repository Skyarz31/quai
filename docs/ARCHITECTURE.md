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

**Phase 1 : aucune dépendance tierce** dans l'application (seulement .NET 8 + WPF). Tests : `xunit` (MIT, projet de tests uniquement).

| Bibliothèque | Licence | Statut |
|---|---|---|
| `WPF-UI` 4.x | MIT | **Écartée.** Terminus l'utilise, mais ses contrôles sont presque tous surchargés ; la retirer réduit le démarrage et la RAM. Les styles sont réécrits dans `Resources/Skin.xaml` avec les valeurs exactes de Terminus, icônes Segoe Fluent. |
| `Microsoft.Data.Sqlite` | MIT | Candidate pour la Phase 2 (cache des tailles de dossiers, étiquettes de couleur). Pas encore ajoutée. |

## Décisions ambiguës

Choix retenu = le plus simple et le plus rapide ; noté ici.

| Décision | Choix | Pourquoi |
|---|---|---|
| Nom du projet | **Quai** | Court, dans l'esprit de « Terminus » (le quai d'une gare). |
| Stack | .NET 8 + WPF | Voir ci-dessus. |
| Durées d'animation | ≤ 150 ms partout | Le brief l'exige (Terminus va jusqu'à 300 ms). |
| Visibilité du dépôt | Privé | Par défaut, modifiable à tout moment. |
| Lancement au démarrage de Windows | Option **désactivée par défaut**, clé `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (valeur `Quai`, lance `Quai.exe --startup`) | Demandé explicitement ; réversible depuis Réglages, sans droits administrateur, ne touche jamais `explorer.exe`. |
| Menu contextuel natif | `IContextMenu/2/3` sur un thread STA dédié, ajouté en asynchrone après le menu Quai | Pas de latence à l'ouverture ; entrées de 7-Zip, Git, etc. conservées. Les interfaces COM sont déclarées « à plat » (sans héritage) pour garantir l'ordre de la vtable. Les verbes déjà fournis par Quai (copier, couper, supprimer, renommer, propriétés…) sont masqués côté natif. |
| Publication | Exécutable unique autonome (`PublishSingleFile`, ReadyToRun, non compressé) | Zéro prérequis. La compression divise la taille par 2,5 mais double la RAM. |
| Suppression | Corbeille par défaut (`SHFileOperation`), définitive seulement via `Maj+Suppr` avec confirmation, ou si la corbeille échoue (confirmation redemandée) | Jamais de perte de données silencieuse. |


## Ajouts de la v0.2

- **Aucune dépendance tierce** ajoutée : ZIP par `System.IO.Compression`, raccourcis par COM `WScript.Shell`, corbeille par `Shell.Application`, tubes nommés par `System.IO.Pipes`.
- **Recherche** (`Services/SearchIndex.cs`) : index des noms en mémoire (tableaux de structures par blocs de 65 536, noms en minuscules), construit en parallèle par dossier de premier niveau avec `FileSystemEnumerable` (liens symboliques non suivis), consultable pendant sa construction, libéré 2 minutes après la fermeture. **Choix : pas de lecture de la MFT / du journal USN**, car elle exige un accès brut au volume, donc une élévation de droits ; la consigne est de ne jamais élever sans le dire. Si un jour souhaité : un second processus élevé, lancé sur demande explicite, qui enverrait l'index par tube nommé.
- **Annuler/rétablir** (`Services/UndoStack.cs`) : pile d'actions inverses (renommage, déplacement, création, corbeille). La restauration de la corbeille passe par le verbe `undelete` du Shell, donc l'emplacement d'origine et les métadonnées sont ceux de Windows.
- **Dossier par défaut** (`Services/DefaultHandler.cs`) : HKCU uniquement, sauvegarde/restauration de la valeur d'origine, testé sur une sous-clé de test (jamais les vraies clés dans les tests). `Quai.exe --cleanup` retire tout.
- **Instance unique** (`Services/SingleInstance.cs`) : mutex nommé + tube nommé réservé à l'utilisateur courant. Le message est un chemin ; il est vérifié (`Directory.Exists`) et jamais exécuté. Désactivé en modes de test (`--secondary`, `--bench`, `--shellmenu`) et avec `--new-instance`.
- **Double volet** : deux `FolderView` indépendants ; le volet actif porte l'état (`_view`, `_crumb`) utilisé par toutes les commandes.
- **Étiquettes** (`Services/LabelStore.cs`) : `%APPDATA%\Quai\labels.json` (chemin → couleur), rien n'est écrit dans les fichiers ni leurs flux NTFS.
