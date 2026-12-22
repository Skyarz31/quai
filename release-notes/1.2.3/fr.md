Un contrôle complet de Wander a trouvé des cas où un fichier pouvait être perdu. Ils sont corrigés ici : mettez à jour.

### Des fichiers pouvaient être perdus
- **« Garder les deux » en déplaçant vers un autre disque** pouvait donner le même nom à deux fichiers, et l'un était détruit.
- **Supprimer là où il n'y a pas de Corbeille** (réseau, clé USB) effaçait pour de bon, sans rien dire. Wander demande maintenant avant.
- **« Réessayer »** remplaçait des fichiers que vous aviez choisi d'ignorer. Il ne refait plus que ce qui a échoué. Reprendre après un plantage demande avant de remplacer un fichier différent.
- **Déplacer un fichier sur lui-même** par un autre chemin (un partage du même PC), puis « Remplacer », le supprimait.

### Des opérations « terminées » trop vite
- Un dossier illisible est maintenant signalé, au lieu d'être oublié dans la copie.
- Un ZIP indique maintenant les fichiers qu'il n'a pas pu inclure. Les documents ouverts ailleurs y sont, quand leur programme le permet.
- Un renommage en masse interrompu ne laisse plus de noms aléatoires.

### Plus de blocages
- **Ordinateur ou NAS éteint** : avec un tel favori, Wander démarre en 2 s au lieu de 43 s, et ne se fige plus quand vous en ouvrez un.
- **Trier ou actualiser avec beaucoup de fichiers sélectionnés** : 0,04 s au lieu de 5 s avec 4 000 fichiers.

### Réglages
- Un fichier de réglages abîmé n'efface plus vos favoris : la version précédente revient.
