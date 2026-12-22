### Plus rapide
- **Recherche** : 3 à 13 fois plus rapide pour la plupart des mots une fois la liste prête (264 784 éléments : « notepad » 4,4 → 0,35 ms, « dll » 21 → 7 ms).
- **Taille des dossiers** : environ 6 fois plus rapide sur un SSD (`C:\Windows` : 4,2 → 0,7 s). Utilisation du disque : 2 à 5 fois.
- **Doublons** : environ 9 fois plus rapide sur un SSD. **Copies vérifiées** : le contrôle d'un fichier de 1 Go est 16 fois plus rapide sur un SSD, 4,5 fois sur un disque dur.
- **Tri de 100 000 fichiers** : 3 à 5 fois plus rapide, et 10 à 12 fois quand la liste est groupée.
- **L'affichage des lignes d'un dossier** prend environ un tiers de temps en moins, les **images** apparaissent 1,4 fois plus vite, et Wander démarre environ 30 ms plus tôt.

### Plus précis
- **La recherche met le meilleur résultat en premier** : le nom exact, puis les noms qui commencent par votre mot, puis un mot à l'intérieur du nom, puis le reste.
- La recherche examine tous les résultats avant de choisir les meilleurs, et les fichiers supprimés ou renommés depuis la lecture de la liste quittent les résultats.
- **Utilisation du disque** : la liste des plus gros fichiers pouvait en oublier. Corrigé.
- Les copies vérifiées sont maintenant comparées octet par octet.

### Pas plus rapide
- Les copies simples et les suppressions : aucune autre méthode essayée n'a fait mieux. Elles étaient déjà 2 à 53 fois plus rapides que l'explorateur Windows sur un SSD.
