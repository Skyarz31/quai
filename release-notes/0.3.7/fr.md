### Modifié
- **Thème Vice City refait** : les deux couleurs du logo de GTA VI, bleu `#395FCE` et rose `#FF8395`, à plat sur un bleu marine profond (nuit) ou un blanc bleuté (jour). Plus de néon, plus de violet.
- **Aucune animation, nulle part** : le squelette de chargement et les barres de progression ne bougent plus, quels que soient les réglages de Windows. L'ouverture, la fermeture, la réduction et la restauration étaient déjà instantanées (mesuré : aucune image intermédiaire).

### Corrigé
- Petit délai possible à chaque clic : la couche stylet/tactile de WPF, qui ralentit les clics de souris sur certains PC, est désactivée. Mesuré dans l'appli : sélectionner un élément prend environ 1 ms, ouvrir un dossier de 4 800 éléments environ 25 ms.
- Les boutons de la barre de titre (réduire, agrandir, restaurer, fermer) ont maintenant un nom pour les lecteurs d'écran.
