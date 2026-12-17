### Corrigé
- **La croix d'un onglet ne faisait rien.** L'onglet capture la souris à l'appui (pour le déplacer) et avalait le relâchement destiné au bouton ; l'onglet se ferme maintenant dès l'appui. Le bouton est aussi plus grand (26 px au lieu de 20) avec une croix plus grosse.

### Amélioré
- **Les dossiers s'ouvrent et se rafraîchissent plus vite** : une ligne de la vue Détails est plus légère à construire et à disposer (la zone de renommage, la surbrillance de dépôt, l'étiquette de couleur et le badge OneDrive ne sont créés qu'au besoin, et le modèle de ligne a moins de couches). La mise en page d'un dossier est passée d'environ 50-60 ms à environ 30 ms dans mes mesures.
