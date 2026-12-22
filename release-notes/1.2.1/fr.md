### Corrigé
- **La mise à jour pouvait échouer** avec « Impossible de créer un fichier déjà existant », quand un Wander lancé avant la mise à jour précédente était encore ouvert. Si vous voyez ce message : redémarrez le PC, puis mettez à jour.
- **La copie d'un très gros fichier était lente** : au-delà d'environ 4 Go, Wander mettait deux fois plus de temps que l'explorateur Windows.

### Beaucoup plus rapide avec les très gros fichiers
Copie d'un fichier de 10 Go, face à l'explorateur Windows :
- sur un SSD : 1,5 s au lieu de 8 s quand le fichier est en mémoire, 3 s au lieu de 7 à 11 s sinon ;
- d'un SSD vers un disque dur : 3 s au lieu de 52 s ;
- depuis un disque dur, fichier en mémoire : 2 s au lieu de 8 à 51 s ;
- d'un endroit à l'autre du même disque dur : 69 s au lieu de 127 s.

La copie est complète et utilisable tout de suite ; Windows finit de l'écrire sur le disque en arrière-plan (environ 10 s sur un SSD, 50 s sur un disque dur). Ne coupez pas le courant pendant ce temps.

### Pas plus rapide
- Un fichier qu'il faut d'abord lire sur un disque dur, et un déplacement d'un disque à l'autre : c'est le disque qui fixe la vitesse. Avant qu'un déplacement supprime l'original d'un gros fichier, Wander attend maintenant que la copie soit vraiment sur le disque.
