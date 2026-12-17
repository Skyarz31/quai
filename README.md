# Quai

Explorateur de fichiers pour Windows 10/11, pensé pour remplacer l'Explorateur Windows : sobre, clavier d'abord, même identité visuelle que Terminus. Gratuit, sans télémétrie, sans compte, sans pub.

> **Version 0.2.0.** Voir le [cahier des charges](docs/BRIEF.md), l'[architecture](docs/ARCHITECTURE.md), le [design](docs/DESIGN.md), la [parité avec l'Explorateur](docs/PARITY.md) et les [mesures de performance](docs/PERF.md) (démarrage ≈ 360 ms : la cible de 300 ms n'est pas atteinte, détails dans PERF).

## Fonctions

- **Quatre thèmes** : Vice City (identité Terminus, nuit bleu-violet et rose), Système (suit Windows), Clair, Sombre (un vrai mode sombre neutre, pas un Vice City assombri). Réglages → Apparence.
- **Exécuter (équivalent de Win+R)** : `Ctrl+Maj+R`, ou tapez n'importe quoi dans la barre d'adresse ou la palette : dossier, programme, `shell:startup`, `ms-settings:`, URL, variables `%APPDATA%`. Historique ; Ctrl+Maj+Entrée pour lancer en administrateur (invite UAC de Windows, jamais automatique).
- **Palette de commandes** `Ctrl+K` : toutes les actions, la recherche ignore les accents.
- **Recherche dans les sous-dossiers** `Ctrl+E` : index des noms en mémoire, résultats instantanés, ce dossier ou tout le lecteur, jokers `*` et `?`. Rien n'est écrit sur le disque.
- **Double volet** `F3` (`Tab` change de volet, `F5`/`F6` copient/déplacent vers l'autre volet) et **volet d'aperçu** `Alt+P` (images, texte, propriétés, dossiers).
- **Renommage en masse** (`F2` sur plusieurs éléments) : rechercher/remplacer, expressions régulières, compteur, modèle `{name}` `{n:3}` `{date}`, casse, aperçu en direct, conflits détectés avant d'écrire.
- **Annuler / rétablir** `Ctrl+Z` / `Ctrl+Y` : copie, déplacement, renommage, création, corbeille (restauration réelle).
- **Étiquettes de couleur** (clic droit → Étiquette de couleur) : enregistrées dans `%APPDATA%\Quai\labels.json`, elles suivent les renommages et déplacements faits dans Quai.
- **Taille des dossiers** (Réglages, ou clic droit → Calculer la taille), calculée en arrière-plan.
- Fil d'Ariane cliquable et modifiable, onglets restaurés au démarrage, précédent / suivant / parent, barre latérale (Favoris, Récents, OneDrive, Corbeille, Réseau, lecteurs avec espace libre).
- Vues Détails / Liste / Icônes (miniatures), tri et colonnes, sélection au clavier, à la souris et au rectangle.
- Copier / couper / coller / glisser-déposer avec file d'opérations (progression, pause, annulation, conflits), suppression vers la corbeille ; suppression définitive seulement avec `Maj+Suppr` + confirmation.
- Menu clic droit Terminus complété par les entrées natives de Windows (7-Zip, Git…), Nouveau ▸ (types de fichiers Windows), ZIP / extraire, raccourci, Terminal.
- Chemins de plus de 260 caractères, noms Unicode, noms réservés Windows refusés proprement.

## Raccourcis

| | |
|---|---|
| `Ctrl+K` | Palette de commandes |
| `Ctrl+Maj+R` | Exécuter… |
| `Ctrl+E` | Rechercher dans les sous-dossiers |
| `Ctrl+L` / `Alt+D` / `F4` | Modifier le chemin |
| `Ctrl+T` / `Ctrl+W` / `Ctrl+Tab` | Nouvel onglet / fermer / suivant (`Maj` : précédent) |
| `Ctrl+N` | Nouvelle fenêtre |
| `Alt+←` / `Alt+→` / `Alt+↑` / `Retour arrière` | Précédent / suivant / dossier parent |
| `Entrée` / `Alt+Entrée` | Ouvrir / propriétés |
| `Ctrl+C` `Ctrl+X` `Ctrl+V` | Copier / couper / coller |
| `Ctrl+Z` / `Ctrl+Y` | Annuler / rétablir |
| `F2` | Renommer (en masse si plusieurs éléments) |
| `Suppr` / `Maj+Suppr` | Corbeille / suppression définitive (confirmée) |
| `Ctrl+Maj+N` | Nouveau dossier |
| `Ctrl+Maj+C` | Copier le chemin |
| `Ctrl+A` / `Échap` | Tout sélectionner / désélectionner |
| `Ctrl+1` `Ctrl+2` `Ctrl+3` | Vue Détails / Liste / Icônes |
| `Ctrl+H` | Fichiers cachés |
| `Ctrl+F` | Filtrer le dossier |
| `Ctrl+B` | Barre latérale |
| `F3` / `Tab` / `F5` `F6` | Double volet / changer de volet / copier, déplacer vers l'autre volet |
| `Alt+P` | Volet d'aperçu |
| `F5` | Actualiser (hors double volet) |

## Installer

Deux exécutables uniques sur la page [Releases](https://github.com/Skyarz31/quai/releases) :

- **`Quai.exe`** (≈ 24 Mo, recommandé) : nécessite le *.NET 8 Desktop Runtime* (déjà présent sur beaucoup de PC ; Windows propose de l'installer sinon). Démarrage le plus rapide.
- **`Quai-autonome.exe`** (≈ 217 Mo) : aucun prérequis, mais plus lent à démarrer (≈ + 600 ms).

Lancez-le où vous voulez, ou utilisez `installer/Install-Quai.ps1` (copie dans `%LOCALAPPDATA%\Programs\Quai`, raccourci du menu Démarrer, entrée « Applications » ; `-Uninstall` retire tout, sans droits administrateur).

Windows SmartScreen peut avertir : l'exécutable n'est pas signé.

### Options qui modifient le registre (toutes désactivées par défaut, réversibles, sans droits administrateur)

- **Lancer au démarrage de Windows** : valeur `Quai` dans `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- **Ouvrir les dossiers avec Quai** : verbe `Quai` défini comme action par défaut de `HKCU\Software\Classes\Directory\shell` et `Drive\shell`. La valeur d'origine est sauvegardée (`HKCU\Software\Quai\DefaultHandlerBackup`) et restaurée à la désactivation. Win+E, le bureau et la barre des tâches restent à l'Explorateur de Windows ; Quai ne touche jamais à `explorer.exe`.
- `Quai.exe --cleanup` retire ces deux options en une commande.

Données : `%APPDATA%\Quai\settings.json` et `labels.json` (supprimez-les pour tout réinitialiser).

## Construire

```powershell
dotnet build src/Quai/Quai.csproj -c Release
dotnet test tests/Quai.Tests/Quai.Tests.csproj
dotnet publish src/Quai/Quai.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:IncludeNativeLibrariesForSelfExtract=true -o pub-fd
```

Mesures : `Quai.exe --bench <dossier>` (voir [PERF](docs/PERF.md)).

## Licence

MIT
