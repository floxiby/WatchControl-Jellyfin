# Watch Control 1.0.0

Plugin serveur Jellyfin 12.4.0 (ABI 12.4.0.0, .NET 10), auteur affiché : floxiby.

## Version 1.0.0

Première publication stable, fondée sur la version 0.1.3 TEST. Le GUID, le stockage et les contrats d’API restent inchangés.

## Nouveautés 0.1.3

- Tâche native Jellyfin « Nettoyer les références Watch Control », quotidienne à 04 h par défaut. Elle est modifiable ou exécutable manuellement depuis Tableau de bord > Tâches planifiées.
- Suppression des seules références Watch Control dont le média ou le compte n’existe plus. Les comptes désactivés et les médias temporairement non accessibles au compte sont conservés. Les fichiers, les positions de lecture et les statistiques historiques ne sont pas modifiés.
- Même moteur de nettoyage pour la tâche et le bouton administrateur de maintenance. Recherches dédupliquées, absence d’écriture si aucun changement, conservation des préférences en cas d’erreur de consultation ou d’annulation avant écriture.
- Audit ciblé : simplification des règles de filtrage, suppression de données et de branchements redondants, réduction des traitements Web périodiques et des écritures sans changement.

## Nouveautés 0.1.2

- Le retrait de « Continuer à regarder » est relu depuis les préférences persistées au chargement de la page, et le filtrage visuel complémentaire couvre également les sections d'accueil personnalisées qui ne passent pas par les endpoints natifs. Le filtre ne s'applique qu'aux lignes de reprise et À suivre et respecte leur portée respective.
- La page « Contenus masqués » contient exclusivement les masquages globaux. Les retraits d'accueil restent consultables et modifiables dans l'administration et s'annulent lors d'une nouvelle lecture.
- Le bouton de masquage sur une fiche utilise uniquement une icône œil (visible) ou œil barré (masqué), placé avant la coche « Vu », après la bande-annonce lorsqu'elle existe.
- Confirmation de retrait simplifiée.
- Nouvelle API GET pour les autres plugins, avec isolation par compte.

## Installation depuis le catalogue Jellyfin

1. Dans le tableau de bord Jellyfin, ouvrir **Plugins > Dépôts**.
2. Ajouter un dépôt nommé **Watch Control** avec l'URL suivante :

```text
https://raw.githubusercontent.com/floxiby/WatchControl-Jellyfin/main/manifest.json
```

3. Ouvrir le catalogue, sélectionner **Watch Control**, installer et redémarrer Jellyfin.
4. Garder JavaScript Injector et Plugin Pages actifs pour les fonctionnalités Web.

Le catalogue est alimenté après compilation, tests et publication de la [version GitHub](https://github.com/floxiby/WatchControl-Jellyfin/releases).

## Installation manuelle

1. Arrêter Jellyfin. Pour mettre à jour depuis une version précédente, remplacer son dossier de plugin par le nouveau dossier de version ; conserver les données et la configuration du plugin.
2. Extraire l'archive binaire dans un nouveau dossier `WatchControl_1.0.0.0` du répertoire des plugins de Jellyfin. Sur une installation Windows classique, le répertoire est `C:\ProgramData\Jellyfin\Server\plugins` (adapter au répertoire de données réel).
3. Redémarrer Jellyfin. Pour l'interface Web, garder JavaScript Injector et Plugin Pages actifs (intégration automatique via leurs interfaces publiques, sur le modèle de Watch Finder).
4. Actualiser le navigateur (Ctrl+F5), puis ouvrir Tableau de bord > Plugins > Watch Control. La page personnelle « Contenus masqués » est enregistrée auprès de Plugin Pages.
5. Si les éléments Web n'apparaissent pas, vérifier les journaux : Watch Control indique le succès de chacun des deux enregistrements (Plugin Pages / JavaScript Injector).

La DLL et les ressources sont indépendantes de Jellyfin Enhanced. Aucun import des anciennes données. Aucun remplacement de fichiers de Jellyfin Web. Aucun redémarrage de serveur effectué par cette archive.

## Fonctionnalités

- Masquer des objets média depuis le menu contextuel et depuis la fiche ; le masquage est personnel et n'est pas une restriction d'accès.
- Retirer de « Continuer à regarder » et « À suivre » depuis le menu de la section correspondante. Confirmation avant ajout. Pour un épisode ou une saison, le retrait porte sur l'identifiant de la série. La prochaine lecture de cette série ou du média efface les retraits manuels. Les masquages globaux restent en place.
- Page personnelle : affichage des seuls masquages globaux, recherche, filtrage par type, tri, affiches, dates, compteur et restauration individuelle. Une référence devenue inaccessible peut être restaurée sans divulguer le titre.
- Progression : quatre modes média (pourcentage, temps vu / durée, dernière lecture, nombre de lectures) et trois modes série (pourcentage, épisodes vus / total, épisodes restants). Le clic fait défiler les modes, mémorisés localement pour le compte. La durée, l'heure de fin et la barre natives restent en place.
- Administration : activation des fonctions, statistiques par catégorie, consultation et modification par compte (y compris recherche d'un média accessible au compte), nettoyage des références invalides, réinitialisation de chaque catégorie et des statistiques.
- Les données sont enregistrées dans `<DataPath>/WatchControl/state.json`. Écriture temporaire puis remplacement atomique ; aucun accès direct à la base de données Jellyfin. Un état illisible n'est pas écrasé.

## Délai natif

Jellyfin possède déjà un délai maximal pour « À suivre » : Watch Control ne le reproduit pas et n'altère ni ses paramètres ni le comportement de la requête.
Le réglage complémentaire « Retrait automatique des lectures abandonnées » s'applique exclusivement à l'endpoint de reprise (`/UserItems/Resume` et route historique). Il est activé avec un délai de 365 jours, configurable ou désactivable. Il filtre les éléments anciens selon leur dernière lecture sans effacer la position et sans enregistrer un masquage permanent. Une nouvelle lecture réaffiche donc naturellement l'élément.

## Filtrage serveur et clients

Le filtre MVC utilise le compte authentifié de la requête. Une requête par clé API ou une requête ciblant explicitement un autre compte n'est pas filtrée avec les préférences du compte appelant. Les endpoints directs de fiche/détail et de lecture ne sont pas bloqués. Les listes natives typées, les suggestions / recommandations et les résultats de recherche compatibles sont filtrés. Si l'API accepte des IDs d'exclusion, les masquages sont transmis avant pagination ; l'exclusion des descendants de séries et saisons est mise en cache 60 s. Une réserve limitée de résultats est demandée sur la première page des sections de reprise / à suivre.

Jellyfin Web applique également les retraits persistés sur les lignes reconnues, même lorsqu’une extension d’accueil utilise un autre endpoint. Le filtrage visuel complémentaire n’efface aucune donnée de lecture. Les clients Android TV, Swiftfin et autres clients natifs sont censés bénéficier du filtrage des endpoints serveur concernés. Ils ne reçoivent pas les boutons ou le texte supplémentaire injectés dans Jellyfin Web. Certaines listes sans paramètre d'exclusion serveur sont filtrées après pagination : elles peuvent présenter une page moins remplie et un compteur approximatif quand plusieurs pages existent. Les interfaces tierces qui utilisent d'autres endpoints ne sont pas garanties.

Les fonctions sont testées au niveau du stockage, de la logique et du DOM simulé. Le chargement sur un serveur Jellyfin réel, la présence du filtre global MVC, l'identification des menus sur les différentes interfaces et la compatibilité des applications natives restent à vérifier sur l’installation réelle.

## API de masquage (v0.1.2)

### HTTP en lecture seule

| Route | Autorisation | Résultat |
|---|---|---|
| `GET /WatchControl/hidden` | Token de session Jellyfin de l'utilisateur courant | Masquages actifs de ce compte |
| `GET /WatchControl/admin/hidden/{userId}` | Token de session Jellyfin d'un administrateur | Masquages actifs de l'utilisateur indiqué |
| `GET /WatchControl/items` | Token de session Jellyfin de l'utilisateur courant | Entrées globales avec métadonnées accessibles |
| `GET /WatchControl/home-filter` | Token de session Jellyfin de l'utilisateur courant | IDs à exclure des lignes d'accueil (usage Web) |

Exemple de requête :

```http
GET /WatchControl/hidden
Authorization: MediaBrowser Token="<TOKEN_JELLYFIN>"
Accept: application/json
```

Exemple de réponse :

```json
{
  "userId": "11111111-1111-1111-1111-111111111111",
  "itemIds": ["22222222-2222-2222-2222-222222222222"],
  "effectiveItemIds": [
    "22222222-2222-2222-2222-222222222222",
    "33333333-3333-3333-3333-333333333333"
  ]
}
```

- `itemIds` : identifiants des masquages globaux explicitement enregistrés.
- `effectiveItemIds` : identifiants explicites et descendants accessibles des séries/saisons masquées.
- Les retraits de « Continuer à regarder » et « À suivre » ne sont jamais inclus dans ces deux listes.
- Si le masquage global est désactivé, les listes sont vides ; les préférences restent stockées.
- 401 sans session utilisateur valide (une clé API seule ne suffit pas), 403 pour une tentative de lecture d'un autre compte depuis une session non administratrice.
- Le client doit traiter les GUID sans distinction de casse ni de tirets.

### API intra-processus (plugins serveur C#)

Méthodes publiques stables, de l'assembly `Jellyfin.Plugin.WatchControl` :

```csharp
Jellyfin.Plugin.WatchControl.WatchControlApi.GetHiddenItemIds(Guid userId);
Jellyfin.Plugin.WatchControl.WatchControlApi.GetHiddenItemIds(Guid[] userIds);
```

La seconde surcharge retourne l'union des masquages globaux des comptes indiqués. L'appel ne renvoie que les identifiants explicites (pas les retraits d'accueil). Une intégration facultative entre plugins peut utiliser la réflexion sur cette classe lorsque Watch Control est installé. Une exception signale l'indisponibilité du stockage, à distinguer d'une liste vide.

Le contrat existant `Jellyfin.Plugin.WatchControl.MovieNightBridge.GetHiddenItemIds(Guid[] userIds)` reste compatible avec Watch Finder.

## Compilation

Depuis le dossier source :
```powershell
dotnet build Jellyfin.Plugin.WatchControl.csproj -c Release
dotnet run --project tests/WatchControl.Tests.csproj -c Release
```

Tests d'interface (Node.js, jsdom installé dans un dossier de travail) :
```powershell
npm install --no-save jsdom
node tests/ui.test.cjs
```

La DLL compilée doit être distribuée avec meta.json et thumb.png. Les ressources d'interface HTML et JavaScript sont intégrées dans la DLL.

## Scénarios de validation sur un serveur Jellyfin

- Masquer un film, une série et un épisode ; vérifier bibliothèque, accueil et recherche, puis la page Contenus masqués. Tester les mêmes médias avec un second compte.
- Retirer un épisode de Continuer à regarder et À suivre ; actualiser la page, vérifier que les retraits restent absents de la ligne concernée, puis vérifier qu'une lecture d'un épisode de la même série rétablit ces lignes. Vérifier la position et le statut vu.
- Restaurer un contenu depuis la page personnelle, puis en tant qu'administrateur.
- Tester les quatre modes de progression média et les trois modes série sur les fiches ; aucun ajout sur les affiches.
- Désactiver séparément chaque fonction et vérifier son comportement.
- Confirmer que le paramètre natif de durée de présence dans À suivre reste inchangé.
- Tester le filtrage sur Android TV et Swiftfin (les commandes supplémentaires sont prévues pour Jellyfin Web).
- Dans Watch Finder, sélectionner plusieurs participants dont un a masqué un film et vérifier que le film est exclu des suggestions.

- Vérifier la présence de la tâche de nettoyage et son horaire. Lancer la tâche après suppression, dans un environnement de test, d’un média référencé et d’un compte référencé ; vérifier que les autres références sont préservées.
