# Quai

Explorateur de fichiers pour Windows 10/11, pensé pour remplacer l'Explorateur Windows : sobre, clavier d'abord, même identité visuelle que Terminus. Gratuit, sans télémétrie, sans compte, sans pub.

> **État : Phase 1 (MVP) terminée.** Voir le [cahier des charges](docs/BRIEF.md), l'[architecture](docs/ARCHITECTURE.md), le [design](docs/DESIGN.md) et les [mesures de performance](docs/PERF.md) (deux cibles de perf ne sont pas encore atteintes : démarrage et RAM, voir PERF).

## Fonctions (Phase 1)

- Fenêtre sans barre de titre, thèmes sombre/clair + palettes Terminus (Vice, Minuit, Neige), suit le thème Windows.
- Fil d'Ariane cliquable et modifiable (`Ctrl+L` / `Alt+D`) avec autocomplétion, onglets (restaurés au démarrage), précédent / suivant / parent.
- Barre latérale : Favoris (glisser-déposer), emplacements, dossiers utilisateur, lecteurs.
- Vues Détails / Liste / Icônes (vignettes d'images), tri et colonnes configurables, sélection souris, clavier et rectangle.
- Copier / couper / coller / glisser-déposer, renommer (`F2` ou clic lent), nouveau dossier / fichier, propriétés, « Ouvrir avec ».
- File d'opérations avec progression, pause, annulation et gestion des conflits (remplacer / ignorer / garder les deux / appliquer à tous).
- Suppression vers la corbeille ; suppression définitive uniquement avec `Maj+Suppr` + confirmation.
- Clic droit au style Terminus, complété par les entrées natives de Windows (7-Zip, Git…) sans ralentir l'ouverture du menu.
- Chemins de plus de 260 caractères, noms Unicode, noms réservés Windows refusés proprement.

## Raccourcis

| | |
|---|---|
| `Ctrl+L` / `Alt+D` | Modifier le chemin |
| `Ctrl+T` / `Ctrl+W` / `Ctrl+Tab` | Nouvel onglet / fermer / suivant (`Maj` : précédent) |
| `Alt+←` / `Alt+→` / `Alt+↑` / `Retour arrière` | Précédent / suivant / dossier parent |
| `Entrée` / `Alt+Entrée` | Ouvrir / propriétés |
| `Ctrl+C` `Ctrl+X` `Ctrl+V` | Copier / couper / coller |
| `F2` | Renommer |
| `Suppr` / `Maj+Suppr` | Corbeille / suppression définitive (confirmée) |
| `Ctrl+Maj+N` | Nouveau dossier |
| `Ctrl+Maj+C` | Copier le chemin |
| `Ctrl+A` / `Échap` | Tout sélectionner / désélectionner |
| `Ctrl+1` `Ctrl+2` `Ctrl+3` | Vue Détails / Liste / Icônes |
| `Ctrl+H` | Fichiers cachés |
| `Ctrl+F` | Filtrer le dossier |
| `F5` | Actualiser |

La palette de commandes (`Ctrl+K`) arrive avec les phases suivantes.

## Installer

`Quai.exe` est un exécutable unique et autonome (aucune installation, aucun prérequis) : lancez-le où vous voulez.

**Lancement au démarrage de Windows** : Réglages → « Lancer Quai au démarrage de Windows ». Option **désactivée par défaut**. Elle écrit une valeur `Quai` dans `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (aucun droit administrateur) ; la décocher la supprime. Quai ne touche jamais à `explorer.exe`.

Données : `%APPDATA%\Quai\settings.json` (supprimez-le pour tout réinitialiser).

## Construire

```powershell
dotnet build src/Quai/Quai.csproj -c Release
dotnet test tests/Quai.Tests/Quai.Tests.csproj
dotnet publish src/Quai/Quai.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Mesures : `Quai.exe --bench <dossier>` (voir [PERF](docs/PERF.md)).

## Licence

MIT
