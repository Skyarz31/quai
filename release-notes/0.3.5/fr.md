### Modifié
- **Un seul fichier à lancer** : le `Quai.exe` de la release est maintenant un minuscule lanceur (15 Ko). Double-clic : la première fois il télécharge Quai avec une barre de progression et le démarre, ensuite il démarre Quai instantanément. Pas d'installeur, rien d'écrit dans Windows (pas de registre, pas de raccourci, pas de droits administrateur) ; Quai vit dans `%LOCALAPPDATA%\Quai\app`. Si le runtime .NET 8 Desktop manque, il télécharge l'édition qui embarque son propre .NET.
- L'application elle-même est publiée sous `Quai-app.exe` (nécessite le runtime .NET 8 Desktop) et `Quai-app-autonome.exe` (aucun prérequis), pour ceux qui préfèrent la lancer depuis un dossier de leur choix.
- `Install-Quai.ps1` disparaît.

### À savoir
- Les versions jusqu'à la 0.3.4 ne peuvent pas passer à celle-ci depuis Quai (leur `Quai.exe` est devenu le lanceur). Télécharge une fois `Quai.exe` depuis la page de la release ; les mises à jour suivantes fonctionnent comme avant.
