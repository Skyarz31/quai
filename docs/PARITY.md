# Parité avec l'Explorateur de fichiers Windows

État au 2026-12-17 (v0.2.0). ✅ fait · ⚠️ partiel (voir note) · ❌ pas fait · ➕ en plus de l'Explorateur.

## Navigation

| Fonction de l'Explorateur | Quai | Note |
|---|---|---|
| Barre d'adresse modifiable, fil d'Ariane cliquable avec sous-dossiers | ✅ | `Ctrl+L`, `Alt+D`, `F4`, autocomplétion |
| Taper une commande dans la barre d'adresse (`notepad`, `shell:startup`, URL) | ✅ | Même comportement que l'Explorateur |
| Précédent / suivant / parent, boutons 4 et 5 de la souris | ✅ | `Alt+←/→/↑`, `Retour arrière` |
| Liste déroulante de l'historique | ❌ | Historique par onglet, accessible avec précédent/suivant |
| Onglets (Windows 11) | ✅ | Glisser pour réordonner, clic milieu pour fermer, restaurés au démarrage |
| Nouvelle fenêtre | ✅ | `Ctrl+N` (un 2e lancement de Quai ouvre un onglet dans la fenêtre existante) |
| Accès rapide / favoris par glisser-déposer | ✅ | Section « Favoris » |
| Fichiers récents | ✅ | « Récents » (dossier Récents de Windows) |
| Ce PC avec espace libre des lecteurs | ✅ | « X libres sur Y » |
| Dossiers utilisateur, OneDrive | ✅ | OneDrive si présent |
| Arborescence avec dossiers dépliables | ✅ | |
| Corbeille | ⚠️ | S'ouvre dans la fenêtre Windows ; la restauration depuis Quai se fait avec `Ctrl+Z` |
| Réseau, chemins UNC `\\serveur\partage` | ⚠️ | Les chemins UNC se tapent et se naviguent ; « Réseau » ouvre la vue Windows |
| Bibliothèques, Linux/WSL dans le volet | ❌ | `\\wsl$\` se tape dans la barre d'adresse |

## Affichage

| Fonction | Quai | Note |
|---|---|---|
| Détails, Liste, Icônes | ✅ | `Ctrl+1/2/3` |
| Miniatures d'images et de vidéos | ✅ | Cache de miniatures de Windows |
| Colonnes triables, redimensionnables, masquables | ⚠️ | Nom, Date de modification, Type, Taille (les colonnes supplémentaires de l'Explorateur : ❌) |
| Fichiers cachés, extensions | ✅ | `Ctrl+H` |
| Volet de navigation (afficher/masquer) | ✅ | `Ctrl+B` |
| Volet d'aperçu et de détails | ✅ | `Alt+P` : images, texte, dossiers, propriétés |
| Tailles d'icônes multiples, mosaïques, contenu | ❌ | Une seule taille d'icône |
| Regrouper par | ❌ | |
| Cases à cocher de sélection | ❌ | |
| Densité compacte | ✅ | Réglages |
| Taper les premières lettres d'un nom pour y aller | ✅ | |

## Opérations sur les fichiers

| Fonction | Quai | Note |
|---|---|---|
| Copier, couper, coller, glisser-déposer (`Ctrl` copie, `Maj` déplace) | ✅ | File d'attente avec progression, pause, annulation |
| Conflits : remplacer / ignorer / garder les deux / appliquer à tous | ✅ | |
| Renommer (`F2`, clic lent) | ✅ | |
| Renommer en masse | ➕ | `F2` sur plusieurs éléments : recherche/remplacement, expressions régulières, compteur, modèle, casse, aperçu |
| Supprimer vers la corbeille, définitivement (`Maj+Suppr`) | ✅ | Confirmation pour la suppression définitive |
| Annuler / rétablir (`Ctrl+Z` / `Ctrl+Y`) | ✅ | Copie, déplacement, renommage, création, mise à la corbeille (restauration réelle) |
| Nouveau dossier / fichier / raccourci / types Windows (Word, BMP…) | ✅ | Entrées `ShellNew` lues dans le registre |
| Propriétés, « Ouvrir avec », « Envoyer vers », partage, 7-Zip, Git… | ✅ | Menu natif de Windows ajouté sous le menu Quai |
| Exécuter en tant qu'administrateur | ✅ | Par le menu natif ; invite UAC de Windows |
| Compresser en ZIP, extraire | ✅ | ZIP uniquement dans Quai (7z, rar : via le menu natif si installé) |
| Copier le chemin | ✅ | `Ctrl+Maj+C` |
| Ouvrir dans le Terminal | ✅ | Terminal Windows, sinon PowerShell |
| Rotation d'image, graver, imprimer, formater, éjecter | ⚠️ | Seulement via le menu natif (verbes de Windows) |
| Statut de synchronisation OneDrive (pastilles) | ❌ | |

## Recherche et lancement

| Fonction | Quai | Note |
|---|---|---|
| Recherche dans les sous-dossiers | ✅ | `Ctrl+E` : noms de fichiers, instantanée, ce dossier ou tout le lecteur, jokers `*` `?` |
| Recherche dans le contenu des fichiers, filtres date/taille | ❌ | |
| Filtre du dossier courant | ➕ | `Ctrl+F` |
| Index NTFS instantané via le journal USN | ⚠️ | Remplacé par un index en mémoire sans droits administrateur (voir ARCHITECTURE.md) |
| **Exécuter (Win+R)** | ✅ | `Ctrl+Maj+R`, ou taper dans la palette `Ctrl+K`, ou dans la barre d'adresse |

## En plus

Double volet (`F3`), palette de commandes (`Ctrl+K`), étiquettes de couleur, taille des dossiers, 4 thèmes (Vice City, Système, Clair, Sombre), dossier par défaut réversible, instance unique.

## Ce que Quai ne fera pas
Remplacer `explorer.exe` comme shell Windows (bureau, barre des tâches, `Win+E`) : explicitement exclu par le cahier des charges.
