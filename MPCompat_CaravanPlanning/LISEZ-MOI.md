# Préparation des caravanes 0.2.1

Module expérimental pour RimWorld 1.7.5041 et Harmony. Il agit sur les fenêtres de formation et de reformation des caravanes. Il ne crée aucune donnée de sauvegarde et n’envoie aucune commande multijoueur. La validation en partie multijoueur reste à faire.

## Fonctionnement

- À l’ouverture et à la réinitialisation, le module regroupe les piles par définition avant comparaison. Lors du changement de quantité, il limite les recherches aux provisions, lits et mécanoïdes concernés. Chaque ligne réutilise la masse et la quantité pendant son affichage.
- La liste évite de retracer les lignes pendant la mise en page. Un clic gauche sur une flèche utilise les positions enregistrées au moment de l’appui et du relâchement. Si vous relâchez sur une autre ligne, la quantité reste inchangée. Les quantités valides et inchangées ne sont plus réécrites pendant la saisie ou l’affichage.
- Le commerce standard et Trade UI Revised peuvent réutiliser les totaux des grandes piles pendant le dessin de chaque ligne. Les deux fenêtres de commerce de la version testée de ColonyTogether 0.64 réutilisent les listes d’objets possibles. Les inventaires des colons et les droits restent vérifiés à chaque passage. Le serveur garde la validation des échanges.
- Pour tester, modifiez les quantités de plusieurs piles puis annulez. Déplacez une pile, rouvrez la fenêtre et contrôlez les quantités et le prix. Recommencez avec un autre joueur.

Avec Vehicle Framework et ColonyTogether, le module rattache les affectations de sièges aux nouveaux objets que crée la synchronisation du véhicule. Il vérifie le véhicule, l’identifiant du siège et le rôle. Il ne fait monter personne et ne modifie aucun droit de contrôle.

Pour le tester, ouvrez la fenêtre de formation en tant qu’invité avec un conducteur déjà à bord du Mule. Attendez quelques actualisations. Recommencez en affectant le conducteur dans la fenêtre. Vérifiez que le siège reste occupé après confirmation et réouverture.

- Le tri réutilise la valeur marchande de chaque objet pendant un seul passage dans la fenêtre.
- Les estimations de nourriture et d’arrivée peuvent partager la recherche du même itinéraire à pied. Chacune garde son propre chemin. Les trajets de véhicules restent gérés par Vehicle Framework.
- Le décompte des couchages ignore les piles qui ne contiennent aucun lit. Le jeu garde la sélection des provisions, le contrôle du poids et la gestion des mécanoïdes.
- Le journal signale les passages de 80 ms ou plus, au maximum une fois toutes les dix secondes. Cherchez `[Caravan Planning]`. Le journal identifie l’événement d’interface et détaille le temps passé dans les commandes de quantité, les icônes et les noms, la masse, les autres colonnes, le tri, la nourriture et l’arrivée. Certaines mesures se recoupent.

## Essai

Si vous avez déjà installé `CaravanPlanning`, fermez RimWorld et le serveur et déplacez ce dossier hors de Mods. Le nouvel emplacement utilise le même identifiant et la même DLL. Gardez une seule copie.

Installez `MPCompat_CaravanPlanning` via RimWebSort ou copiez le dossier dans RimWorld/Mods et activez-le après Harmony et Vehicle Framework si présent. Synchronisez la version et l’ordre sur le serveur et les clients avant le démarrage. Pour revenir en arrière, désactivez le module.

Sur une copie de test, comparez le même groupe, le même stock et le même trajet avec et sans le module. Ouvrez Articles, changez d’onglet et modifiez plusieurs quantités. Testez aussi la reformation et la sélection manuelle des provisions. Vérifiez le poids, les quantités, la nourriture, la durée et les inventaires reçus.

À pied puis avec un véhicule, appuyez sur une flèche, glissez vers une autre ligne et relâchez. Les deux quantités doivent rester inchangées. Après un clic normal, déplacez la souris et vérifiez que seule la quantité de la ligne cliquée change. Testez aussi la saisie directe, le défilement, les icônes et les infobulles.

Le test hors jeu sur 512 lignes a réduit les lectures de valeur marchande de 9 980 à 512 sans modifier le tri. Le gain de temps réel reste à mesurer.
