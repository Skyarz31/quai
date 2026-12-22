### Plus rapide
- **Déplacer un gros fichier vers un autre disque** : 3 s au lieu de 55 s pour 10 Go, d'un SSD vers un disque dur (l'explorateur Windows : 52 s).

### Pourquoi c'est sûr
- L'original est d'abord seulement caché. Wander le supprime une fois la copie vraiment écrite sur le disque, environ une minute plus tard : c'est à ce moment que la place se libère.
- Si le courant saute entre-temps, Wander termine le déplacement à son prochain démarrage, ou remet l'original à sa place si la copie est abîmée. [Les détails, en anglais](https://github.com/Skyarz31/wander/blob/main/docs/HOW-IT-WORKS.md#big-files-finished-before-the-disk-is).
- Pour les fichiers de plus de 256 Mo, entre deux disques internes. Le reste fonctionne comme avant.
