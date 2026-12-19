# Audit Watch Control 0.1.3 TEST

## Périmètre
Stockage, API personnelle et administrative, filtre Jellyfin, cache d'exclusions, intégration et scripts Web, pages de gestion, tests et ressources embarquées.

## Corrections
- Stockage : pas de copie complète ni d'écriture sur les changements idempotents ou les réinitialisations vides. Comptage agrégé des restaurations.
- Nettoyage : instantané protégé, résolution des médias hors verrou, recherche unique par identifiant média, validation avant commit. Les entrées ajoutées à nouveau pendant une consultation sont préservées. Aucune suppression de fichier média ou d'utilisateur.
- Filtrage : une seule règle de sélection des exclusions par portée, utilisée aussi par l'API accueil.
- Cache : retrait du tableau source inutilisé, clé et expiration conservées.
- API : branches de restauration regroupées, ancien contrat public MovieNightBridge conservé ; suppression du relais interne inutilisé.
- Web : détection des évolutions DOM et des données, vérifications périodiques légères au lieu d'un cycle complet de rendu chaque seconde ; pas de rendu planifié si la réponse de configuration ou d'exclusions n'a pas changé. Retrait d'un paramètre inutilisé.
- Les implémentations locales d'authentification des trois scripts restent intentionnellement autonomes : le script injecté et les deux pages embarquées n'ont pas le même cycle de chargement.

## Limites
L'audit ne révèle pas d'autre code mort évident dans le périmètre examiné. Il ne prouve pas l'absence de tout code inutilisé dans les points d'entrée publics ou dynamiques. La compilation et les tests automatisés sont vérifiés séparément. Pas de profilage en charge ni d'exécution sur un serveur Jellyfin réel. Vérifier la tâche planifiée et les intégrations Web sur l'installation cible avant diffusion stable.
