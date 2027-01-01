# Préparation des caravanes 0.5.0

Module expérimental pour RimWorld 1.7.5041 et Harmony. Il agit sur les fenêtres de formation et de reformation des caravanes. Il ne crée aucune donnée de sauvegarde et n’envoie aucune commande multijoueur. La validation en partie multijoueur reste à faire.

## Fonctionnement

- Avec la version vérifiée de Multiplayer 0.64, les comparaisons de piles et les ajustements automatiques du brouillon utilisent le mécanisme de consultation locale de Multiplayer. Les stocks sont relus à chaque ouverture. Les commandes manuelles et la validation du départ gardent leur fonctionnement habituel.
- Cherchez `[Caravan Planning] open ms` dans le journal du client. La mesure couvre la préparation de la fenêtre, les pions, les objets et la sélection automatique. Le journal indique aussi le nombre de consultations locales et de lignes. Le temps avant PostOpen et le premier affichage sont exclus.

- Lors de la formation ou de la reformation d’une caravane, chaque animal affiche son sexe et son âge biologique en années entières. Un animal nommé apparaît sous la forme `Daisy, muffalo (femelle, 4)`. Le nom d’espèce des animaux numérotés reste affiché une seule fois. Avant le premier anniversaire, l’âge affiché est `0`. La recherche, le tri, les noms des colons et le commerce restent inchangés. Cette adaptation de la [fonction d’arl85 intégrée à Tiny Tweaks](ThirdPartyNotices.md) ne nécessite aucun autre mod.
- À l’ouverture et à la réinitialisation, le module regroupe les piles par définition avant comparaison. Lors du changement de quantité, il limite les recherches aux provisions, lits et mécanoïdes concernés. Chaque ligne réutilise la masse et la quantité pendant son affichage.
- Les quatre flèches d’origine restent accessibles à DragSelect. Un clic simple utilise les positions de l’appui et du relâchement. Lors d’un glissement maintenu, DragSelect choisit les lignes à modifier.
- Les lignes de cargaison non concernées réservent leur identifiant de saisie sans traiter la quantité. Un changement d’onglet déjà pris en compte évite ce traitement. L’affichage conserve tous les champs visibles. Le journal indique le nombre de commandes évitées avec `skipped`.
- Les listes de provisions, de lits et de voyageurs sont réutilisées si les piles et les lignes restent les mêmes. Les quantités et les limites sont toujours calculées en direct. Le premier affichage prépare le filtre alimentaire global du jeu pour éviter sa création lors de la confirmation des sièges.
- Le commerce standard et Trade UI Revised peuvent réutiliser les totaux des grandes piles pendant le dessin de chaque ligne. Les deux fenêtres de commerce de la version testée de ColonyTogether 0.64 réutilisent les listes d’objets possibles. Les inventaires des colons et les droits restent vérifiés à chaque passage. Le serveur garde la validation des échanges.
- Pour tester, modifiez les quantités de plusieurs piles puis annulez. Déplacez une pile, rouvrez la fenêtre et contrôlez les quantités et le prix. Recommencez avec un autre joueur.

Avec Vehicle Framework et ColonyTogether, le module rattache les affectations de sièges aux nouveaux objets que crée la synchronisation du véhicule. Il vérifie le véhicule, l’identifiant du siège et le rôle. Il ne fait monter personne et ne modifie aucun droit de contrôle.

Pour le tester, ouvrez la fenêtre de formation en tant qu’invité avec un conducteur déjà à bord du Mule. Attendez quelques actualisations. Recommencez en affectant le conducteur dans la fenêtre. Vérifiez que le siège reste occupé après confirmation et réouverture.

- Le tri réutilise la valeur marchande de chaque objet pendant un seul passage dans la fenêtre.
- Les estimations de nourriture et d’arrivée peuvent partager la recherche du même itinéraire à pied. Chacune garde son propre chemin. Les trajets de véhicules restent gérés par Vehicle Framework.
- Le décompte des couchages ignore les piles qui ne contiennent aucun lit. Le jeu garde la sélection des provisions, le contrôle du poids et la gestion des mécanoïdes.
- Le journal signale les passages de 80 ms ou plus, au maximum une fois toutes les dix secondes. Cherchez `[Caravan Planning]`. Le journal identifie l’événement d’interface et détaille le temps passé dans les commandes de quantité, les icônes et les noms, la masse, les autres colonnes, le tri, la nourriture et l’arrivée. Certaines mesures se recoupent.

## Essai

Dans les deux fenêtres de caravane, comparez le sexe et l’âge d’un animal nommé et d’un animal numéroté avec leur fiche. Survolez un nom tronqué pour afficher le texte complet.

Si vous avez déjà installé `CaravanPlanning`, fermez RimWorld et le serveur et déplacez ce dossier hors de Mods. Le nouvel emplacement utilise le même identifiant et la même DLL. Gardez une seule copie.

Installez `MPCompat_CaravanPlanning` via RimWebSort ou copiez le dossier dans RimWorld/Mods et activez-le après Harmony et Vehicle Framework si présent. Synchronisez la version et l’ordre sur le serveur et les clients avant le démarrage. Pour revenir en arrière, désactivez le module.

Sur une copie de test, comparez le même groupe, le même stock et le même trajet avec et sans le module. Ouvrez Articles, changez d’onglet et modifiez plusieurs quantités. Testez aussi la reformation et la sélection manuelle des provisions. Vérifiez le poids, les quantités, la nourriture, la durée et les inventaires reçus.

À pied puis avec un véhicule, cliquez sur une flèche puis déplacez la souris après le relâchement. Vérifiez que seule la ligne cliquée change. Avec DragSelect, maintenez le bouton enfoncé en passant sur plusieurs lignes et vérifiez que le relâchement n’ajoute rien. Sans DragSelect, relâcher sur une autre ligne doit annuler le clic. Testez aussi la saisie directe, le défilement et les changements d’onglet.

Le test hors jeu sur 512 lignes a réduit les lectures de valeur marchande de 9 980 à 512 sans modifier le tri. Le gain de temps réel reste à mesurer.
