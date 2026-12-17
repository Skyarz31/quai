### Nouveau
- **Quai explique maintenant pourquoi** : quand un élément ne peut pas être supprimé, déplacé ou copié, une fenêtre liste chaque élément avec la raison, pourquoi Windows se comporte ainsi, et que faire. Elle nomme le programme qui a le fichier ouvert (« Ouvert dans Word »), indique quand l'élément est protégé par Windows lui-même ou quand vous n'avez pas la permission (avec son propriétaire), et couvre les disques pleins, les lecteurs ou partages réseau inaccessibles, les noms refusés par Windows, les chemins trop longs, OneDrive hors ligne et les disques endommagés.
- **Réessayer en administrateur** : quand c'est une permission manquante qui bloque, la fenêtre propose « Réessayer en administrateur… ». Windows demande de confirmer (sa propre fenêtre), les éléments sont supprimés définitivement, et Quai refuse de toucher au dossier Windows, aux racines de disque et aux dossiers de profil. Rien n'est jamais élevé sans ce clic.
- Supprimer un dossier ne s'arrête plus au premier élément impossible à retirer : tout le reste est supprimé et chaque élément bloqué est listé.

### Modifié
- `Quai.exe` est de nouveau l'application elle-même (ni lanceur, ni script d'installation) : on le télécharge et on le lance. `Quai-autonome.exe` embarque son .NET pour les PC sans le runtime .NET 8 Desktop.
