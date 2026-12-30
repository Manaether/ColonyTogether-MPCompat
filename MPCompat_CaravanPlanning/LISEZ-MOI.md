# Préparation des caravanes 0.1.0

Module expérimental pour RimWorld 1.7.5041 et Harmony. Il agit sur les fenêtres de formation et de reformation des caravanes. Il ne crée aucune donnée de sauvegarde et n’envoie aucune commande multijoueur. La validation en partie multijoueur reste à faire.

## Fonctionnement

- Le tri réutilise la valeur marchande de chaque objet pendant un seul passage dans la fenêtre.
- Les estimations de nourriture et d’arrivée peuvent partager la recherche du même itinéraire à pied. Chacune garde son propre chemin. Les trajets de véhicules restent gérés par Vehicle Framework.
- Le décompte des couchages ignore les piles qui ne contiennent aucun lit. Le jeu garde la sélection des provisions, le contrôle du poids et la gestion des mécanoïdes.
- Le journal signale les passages de 80 ms ou plus, au maximum une fois toutes les dix secondes. Cherchez `[Caravan Planning]`. Les durées indiquent le total, le tri, la modification des quantités, la nourriture, l’arrivée et la recherche du trajet. Cette dernière est comprise dans les estimations.

## Essai

Si vous avez déjà installé `CaravanPlanning`, fermez RimWorld et le serveur et déplacez ce dossier hors de Mods. Le nouvel emplacement utilise le même identifiant et la même DLL. Gardez une seule copie.

Installez `MPCompat_CaravanPlanning` via RimWebSort ou copiez le dossier dans RimWorld/Mods et activez-le après Harmony et Vehicle Framework si présent. Synchronisez la version et l’ordre sur le serveur et les clients avant le démarrage. Pour revenir en arrière, désactivez le module.

Sur une copie de test, comparez le même groupe, le même stock et le même trajet avec et sans le module. Ouvrez Articles, changez d’onglet et modifiez plusieurs quantités. Testez aussi la reformation et la sélection manuelle des provisions. Vérifiez le poids, les quantités, la nourriture, la durée et les inventaires reçus.

Le test hors jeu sur 512 lignes a réduit les lectures de valeur marchande de 9 980 à 512 sans modifier le tri. Le gain de temps réel reste à mesurer.
