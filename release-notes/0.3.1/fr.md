### Nouveautés
- **Indépendant de l'Explorateur Windows** : la corbeille et le réseau s'ouvrent maintenant dans Quai. La corbeille affiche l'emplacement d'origine et la date de suppression de chaque élément, avec *Restaurer*, *Tout restaurer*, *Supprimer définitivement* et *Vider la corbeille* (boutons au-dessus de la liste, clic droit, palette). Déposez des fichiers sur la corbeille de la barre latérale pour les supprimer. `\\ordinateur` liste les dossiers partagés d'un ordinateur.
- **Les emplacements Windows restent dans Quai** : `shell:startup`, `shell:appdata`, `shell:RecycleBinFolder` et les autres emplacements `shell:`, depuis la barre d'adresse ou Exécuter, s'ouvrent comme des dossiers dans Quai, ainsi que les raccourcis (`.lnk`) qui pointent vers un dossier.
- **Aucune animation** : les fenêtres s'ouvrent, se ferment, se réduisent et se restaurent instantanément, et les menus, info-bulles et listes déroulantes apparaissent sans fondu ni glissement. Seuls les indicateurs de chargement bougent.

### Modifié
- La restauration depuis la corbeille (y compris `Ctrl+Z` après une suppression) ne passe plus par le shell Windows : elle est plus rapide, n'écrase jamais un fichier existant (la copie restaurée reçoit le suffixe « (restored) ») et recrée un dossier manquant.
