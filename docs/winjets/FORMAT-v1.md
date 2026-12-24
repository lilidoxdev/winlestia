# Format Winjet v1 (`winjet/1`)

Spécification publique du format des paquets Winjets de Winlestia. Un Winjet est un widget de bureau décrit par des données JSON : Winlestia l'affiche, le paquet ne contient aucun code.

- Schémas JSON (draft 2020-12) : [`schema/manifest.schema.json`](schema/manifest.schema.json) et [`schema/widget.schema.json`](schema/widget.schema.json).
- Gabarit à remplir : [`template/`](template/). Exemple complet : [`examples/com.exemple.citation/`](examples/com.exemple.citation/).
- Guide pas à pas : [`MON-PREMIER-WINJET.md`](MON-PREMIER-WINJET.md).

Les schémas décrivent la forme du JSON ; Winlestia applique en plus des contrôles (références, hôtes, limites) listés plus bas. Un paquet qui passe les schémas peut donc encore être refusé à l'import, avec un message en français qui indique le chemin fautif.

## 1. Contenu d'un paquet

Un paquet est un fichier ZIP ou un dossier contenant, **à la racine** :

```
manifest.json      obligatoire
widget.json        obligatoire
preview.png        facultatif (aperçu, 1 Mo et 1600 x 1000 pixels au plus)
assets/            facultatif : images et JSON de données locales
```

Dans un ZIP, ces fichiers sont à la racine de l'archive, pas dans un dossier intermédiaire. Rien d'autre n'est permis à la racine (pas de `README.md`, pas de `LICENSE`) : tout autre fichier va sous `assets/`.

### Limites

| Élément | Limite |
|---|---|
| Taille du ZIP | 5 Mio |
| Taille décompressée | 20 Mio |
| Entrées | 200 au plus |
| Profondeur des dossiers | 4 au plus |
| Chemins | relatifs ; ni chemin absolu, ni `..`, ni lien, ni nom réservé Windows (`CON`, `NUL`, `COM1`...) |
| Extensions | `.json .png .jpg .jpeg .webp .gif .txt .md` |
| Fichier JSON | 256 Kio chacun, profondeur 32 au plus, sans commentaires ni virgule finale |
| Mise en page | 500 noeuds, 12 niveaux d'imbrication, 64 enfants par conteneur |
| Réglages | identifiants uniques |
| État (`state`) | 24 clés au plus ; valeur initiale de 100 caractères au plus |
| Sources (`data`) | 8 au plus |
| Réponse réseau | 512 Kio au plus par appel, délai de 10 s |

Tout autre contenu (script, exécutable, QML, extension non listée) fait échouer l'import. Les JSON sont lus comme des données : aucun fichier du paquet n'est exécuté ni chargé comme du code.

## 2. `manifest.json`

```json
{
  "format": "winjet/1",
  "id": "com.exemple.horloge",
  "name": "Horloge",
  "version": "1.0.0",
  "author": "Nom déclaré",
  "description": "Une phrase.",
  "license": "MIT",
  "homepage": "https://exemple.com",
  "compatibility": { "winlestia": ">=0.9.2" },
  "permissions": { "network": ["api.coingecko.com"] }
}
```

| Champ | Obligatoire | Règle |
|---|---|---|
| `format` | oui | exactement `"winjet/1"` |
| `id` | oui | `^[a-z0-9]+(\.[a-z0-9-]+){1,4}$`, 3 à 64 caractères. Sert d'identité : réimporter le même `id` met le paquet à jour. Convention : nom de domaine inversé (`com.exemple.horloge`). Le préfixe `winlestia.` est celui des paquets inclus : évitez-le. |
| `name` | oui | nom affiché |
| `version` | oui | SemVer `x.y.z` (`1.0.0`) |
| `author` | oui | nom déclaré par le créateur ; affiché tel quel à l'import, Winlestia ne le vérifie pas |
| `description` | non | une phrase |
| `license` | non | identifiant de licence (`MIT`...) |
| `homepage` | non | adresse `https://` ; son hôte est accepté par l'action `openUrl` |
| `compatibility.winlestia` | non | version minimale, éventuellement bornée : `>=0.9.2`, `>=0.9.2 <2.0.0` |
| `permissions.network` | non | liste de noms d'hôte exacts, en minuscules, sans schéma, sans port, sans chemin, sans joker. Vide par défaut. |

Tout champ inconnu est une erreur.

## 3. `widget.json`

```json
{
  "size": { "default": [352, 168], "min": [168, 168], "max": [720, 352] },
  "settings": [ ],
  "state": { "mode": "face" },
  "data": { },
  "layouts": [ { "minWidth": 0, "root": { "type": "column", "children": [ ] } } ]
}
```

Seuls `size.default` et `layouts` sont obligatoires.

### 3.1 Taille et grille

Les tailles sont en pixels logiques (indépendants du DPI). La grille a une cellule de 168 px et une gouttière de 16 px :

| Cellules | 1 | 2 | 3 | 4 |
|---|---|---|---|---|
| Pixels | 168 | 352 | 536 | 720 |

La même échelle vaut en hauteur : `[352, 168]` est un format 2 x 1. `size.min` est au moins `[120, 120]` (valeur par défaut), `size.max` au plus `[1600, 1000]` (valeur par défaut). L'utilisateur redimensionne la carte entre ces bornes ; `default` est ramené dans l'intervalle.

### 3.2 Réglages (`settings`)

Les réglages sont modifiables par l'utilisateur, par instance. Champs communs : `id` (une lettre puis lettres, chiffres ou `_`, 32 caractères au plus, unique), `type`, `label` (texte affiché), `default`.

| `type` | Champs en plus | `default` |
|---|---|---|
| `toggle` | | vrai ou faux |
| `text` | `maxLength` (facultatif) | texte |
| `choice` | `options` : `[{ "value": "7d", "label": "7 jours" }]`, au moins une | l'une des `value` |
| `number` | `min`, `max` (facultatifs) | nombre compris entre `min` et `max` |

Lecture dans les expressions : `settings.<id>`.

### 3.3 État d'instance (`state`)

`state` déclare des clés avec leur valeur initiale (texte, nombre ou vrai/faux). Seules les actions `setState` et le bloc `buttons` peuvent les modifier, et seulement pour une clé déclarée. L'état est propre à chaque instance posée sur le bureau. Lecture : `state.<clé>`. Le bloc `note` écrit lui aussi dans une clé déclarée (texte de 4 000 caractères au plus à l'exécution, retours à la ligne compris ; la valeur initiale reste limitée à 100 caractères).

### 3.4 Sources de données (`data`)

Le nom de la source (une lettre puis lettres, chiffres ou `_`) devient `data.<nom>` dans les expressions.

```json
"data": {
  "demo": { "type": "file", "path": "assets/donnees.json" },
  "live": { "type": "http", "url": "https://api.exemple.com/v1/prix", "refresh": 300,
            "enabledWhen": "settings.source == 'live'" }
}
```

- `file` : un JSON du paquet sous `assets/` (obligatoire : `path`). Lu localement, hors ligne.
- `http` : un JSON distant. `url` en `https://` seulement, dont l'hôte figure dans `permissions.network` ; sans cela l'import échoue. `refresh` : intervalle en secondes, 300 par défaut, **minimum 60** (une valeur plus petite est relevée à 60), 86 400 au plus. `enabledWhen` : condition ; tant qu'elle est fausse, la source n'est jamais appelée.

- `market` : cours en direct de cryptomonnaies via Binance. Obligatoire : `symbols` (1 à 4 symboles en majuscules, ex. `["BTC", "ETH", "SOL"]`) ; facultatif : `enabledWhen`. Le manifeste doit déclarer `api.binance.com` et `stream.binance.com` dans `permissions.network`. Valeur : `{ "live", "updated", "symbols": { "BTC": { "price", "change24h", "candles": { "1h": [...], "1j": [...], "1s": [...], "1m": [...] } } } }`. `change24h` est en pourcents (2.41 pour +2,41 %). Chaque bougie est `[t, o, h, l, c]`. Les mises à jour arrivent en direct, au plus une fois par seconde ; `live` vaut `false` quand le flux est coupé.

  `provider` (facultatif) : `"binance"` (défaut) ou `"yahoo"` (actions, indices, devises). Avec `"yahoo"`, le manifeste doit déclarer `query1.finance.yahoo.com` dans `permissions.network` (et non les hôtes Binance) ; chaque symbole respecte `^[A-Z0-9^.=-]{1,15}$` (`AAPL`, `^GSPC`, `EURUSD=X`). Valeur : `{ "live": false, "symbols": { "AAPL": { "status", "name", "price", "change24h", "history", "candles" } } }` : `status` vaut `ok` ou `error` (un titre en échec n'empêche pas les autres), `history` est la liste des dernières clôtures (60 valeurs au plus), `candles` les bougies `[t, o, h, l, c]`. `live` vaut toujours `false` : les cours sont relus à l'intervalle `refresh`, sans flux.
- `calendar` : agenda ICS en lecture seule. Obligatoire : `url`, soit une expression seule `"{{settings.agenda}}"` (adresse saisie par l'utilisateur dans un réglage `text`), soit une adresse `https://` littérale dont l'hôte figure dans `permissions.network` ; facultatifs : `refresh` (secondes, de 300 à 86 400, 900 par défaut) et `enabledWhen`. Seuls `https://` et `webcal://` (lu comme `https://`) sont acceptés, port 443 uniquement, sans identifiants dans l'adresse, réponse de 2 Mio au plus ; une adresse non publique est refusée à la connexion. Valeur : `{ "status", "count", "events": [{ "title", "location", "start", "end", "allDay", "timeLabel", "dayLabel" }] }`. `status` vaut `ok`, `unconfigured` (réglage vide) ou `error`. La fenêtre couvre aujourd'hui et les 6 jours suivants, 12 événements au plus, triés par début. Les règles de récurrence `RRULE` prises en charge sont `DAILY`, `WEEKLY` et `MONTHLY` avec `INTERVAL`, `COUNT`, `UNTIL`, `BYDAY` (hebdomadaire seulement) et `EXDATE` ; toute autre règle (`YEARLY`, `BYMONTHDAY`, `BYSETPOS`...) n'est pas développée.

```json
"data": { "market": { "type": "market", "symbols": ["BTC", "ETH", "SOL"] } }
```

Une source indisponible ne bloque pas la carte : les chemins `data.*` sans valeur sont simplement vides, et le dernier résultat en cache est réutilisé en cas d'échec.

### 3.5 Mises en page (`layouts`)

`layouts` est une liste ordonnée. Chaque entrée :

```json
{ "minWidth": 340, "minHeight": 300, "root": { "type": "row", "children": [ ] } }
```

`minWidth` est obligatoire, `minHeight` facultatif. Winlestia retient **la dernière entrée** dont `minWidth` et `minHeight` sont satisfaits par la taille réelle de la carte. Ordonnez-les donc de la plus petite à la plus grande et faites commencer la liste par `"minWidth": 0`, qui couvre tous les cas. Comme la cellule 2 x 1 mesure 352 px, un seuil de 340 repère « au moins 2 colonnes » et 520 « au moins 3 ».

Chaque mise en page est un arbre complet : elle ne dépend pas des précédentes.

## 4. Conteneurs

Quatre conteneurs, tous avec `children` (liste de conteneurs et de blocs) :

| `type` | Rôle |
|---|---|
| `column` | enfants empilés verticalement |
| `row` | enfants alignés horizontalement |
| `stack` | enfants superposés |
| `grid` | grille ; `columns` (1 à 12) obligatoire |

Propriétés communes : `gap` (espace entre enfants, entier de 0 à 1000), `padding` (marge intérieure), `align` (`start`, `center`, `end`, `stretch`), `grow` (poids de répartition de l'espace restant), `visibleWhen` (condition ; faux = non affiché), `action` (rend le conteneur cliquable).

## 5. Blocs

Les blocs n'ont pas d'enfants. Une valeur de type texte accepte des expressions `{{ ... }}` (section 6) sauf mention contraire ; les valeurs d'énumération sont littérales. Les propriétés `visibleWhen`, `grow`, `gap`, `padding` sont acceptées par l'import sur tout noeud ; ce document et les schémas les déclarent sur les conteneurs, et les paquets fournis enveloppent un bloc dans une `column` quand ils en ont besoin.

| Bloc | Propriétés (obligatoires en gras) |
|---|---|
| `text` | **`text`**, `style` (`title`, `label`, `body`, `caption`, `display`, `mono`, `icon`, `eyebrow`, `glyph`), `align` (`start`, `center`, `end`), `maxLines`, `tone` (`primary`, `secondary`, `accent`, `signed`, `faint`), `action`, `visibleWhen` (comme sur les conteneurs). `glyph` : nom de Material Symbols en petite taille (20 px), pour les lignes denses ; `eyebrow` : majuscules, petite taille, graisse 600, interlettrage large, couleur d'accent par défaut ; `display` : chiffres légers (300) à interlettrage serré ; `title` : gras. `faint` : texte principal à 0,45 d'opacité. Un texte qui change se fond en 220 ms avec un glissement de 4 px |
| `image` | **`src`** (chemin sous `assets/`, image `.png .jpg .jpeg .webp .gif`), `fit` (`contain`, `cover`), `radius`, `action` |
| `clock` | **`variant`** (`analog`, `digital`), `showSeconds` ou `seconds` (vrai/faux ou expression), `format` (`HH:mm`, `HH:mm:ss`...), `timezone` (nom IANA, ex. `Europe/Paris` ; vide = fuseau local) |
| `calendar` | **`variant`** (`month`, `day`), `firstDay` (`monday`, `sunday`, valeur littérale), `nav` (vrai/faux ou expression, mois : chevrons précédent/suivant visibles au survol, glissement de 24 px au changement de mois ; le mois courant revient quand la carte est réaffichée) |
| `list` | **`items`** (expression vers un tableau), **`title`**, `subtitle`, `trailing` (**noms de champs** de chaque élément, sans accolades), `max`, `bar`, `group` (champ dont la valeur donne un en-tête de groupe, affiché à chaque changement de valeur), `icon` (champ contenant un nom de Material Symbols : pastille d'icône), `relative` (champ contenant une date ISO ou des secondes epoch : affiche « dans 1 h » pour un événement à venir le jour même ; avec `past` vrai, « il y a 2 j » pour une date passée), `accent` (vrai/faux : barre d'accent de 3 px à gauche de chaque ligne, d'opacité variable selon la ligne), `tiles` (1 à 6 : disposition en tuiles d'icône sur ce nombre de colonnes). Les lignes apparaissent en fondu, décalées de 30 ms, uniquement quand le contenu change réellement |
| `chart` | **`series`** (expression vers un tableau de nombres ou de paires `[t, v]`), `variant` (`line`, `area`, `bars`, `candles`, `spark` : courbe fine, aire en dégradé d'accent et point final, sans axes), `axes` (vrai/faux), `period` (texte), `color` (rôle de palette), `hover` (vrai/faux : réticule au survol ; la valeur survolée est écrite dans `state.hover`, à déclarer dans `state`), `valueFormat` (`currency`, `percent`, `number`). Avec `candles`, la série est un tableau de `[t, o, h, l, c]` |
| `stat` | **`value`**, `label`, `delta` (nombre signé, coloré selon le signe), `action` |
| `progress` | **`value`** (0 à 1), `variant` (`ring`, `bar`), `label`, `from` (0 à 1 : avec `bar`, la barre couvre l'intervalle de `from` à `value`, pour une plage de températures), `thickness` (épaisseur de l'anneau, 1 à 16 px), `big` (vrai/faux : grand nombre centré dans l'anneau). Les valeurs s'animent en 450 ms |
| `dots` | **`matrix`** (expression vers un tableau 2D de nombres de 0 à 1) ou **`pattern`** (`pulse`, `ripple`, `torus`, animé seulement au survol de la carte ou pendant une lecture audio, fixe au repos), `shape` (`circle`, `square`) |
| `buttons` | **`options`** (`[{ "value": "a", "label": "A" }]`, 16 au plus), **`bind`** (`state.<clé>`, clé déclarée dans `state`) |
| `media` | `showArt`, `showProgress`, `showControls`, `backdrop` (pochette floutée et assombrie en fond de carte), `pill` (commandes précédent/lecture/suivant dans une pastille flottante) (vrai/faux ou expression) : carte de lecture en cours avec pochette, titre, artiste, progression et commandes ; un clic sur la barre de progression déplace la lecture si le lecteur le permet |
| `visualizer` | `bars` (8 à 64) : barres animées pendant la lecture |
| `note` | **`key`** (clé déclarée dans `state`, valeur texte de 4 000 caractères au plus, retours à la ligne compris), `placeholder` (100 caractères au plus), `grow`, `visibleWhen` : zone de texte multiligne modifiable, enregistrée dans l'état de l'instance. Un clic dans la zone donne le clavier à la carte le temps de la saisie ; la carte reste au fond du bureau. |
| `spacer` | aucune : espace flexible |
| `divider` | aucune : filet de séparation |

Le contenu s'adapte automatiquement à la taille de la carte : inutile de multiplier les mises en page pour agrandir ou réduire les textes. Une mise en page de plus ne sert qu'à changer la disposition.

Exemple de `list` : avec `"items": "{{ data.demo.jours }}"` et `"title": "jour"`, chaque ligne affiche le champ `jour` de l'élément. Les valeurs sont affichées telles qu'elles sont dans le JSON : préparez-les déjà mises en forme.

## 6. Expressions et conditions

### Expressions

Dans une chaîne : `{{ chemin | filtre:arg | filtre }}`. Le texte autour des accolades est conservé : `"Total : {{ data.x.total | number:2 }} €"`.

Chemins permis :

| Chemin | Valeur |
|---|---|
| `settings.<id>` | réglage |
| `state.<clé>` | état d'instance |
| `data.<source>.<chemin>` | contenu de la source, champs séparés par des points |
| `a.b[state.x].c[state.y]` | indexation : l'indice est un chemin, un nombre ou un texte entre apostrophes |
| `media.title`, `media.artist`, `media.album`, `media.art`, `media.app` | lecture en cours (texte) |
| `media.playing`, `media.canNext`, `media.canPrev` | lecture en cours (vrai/faux) |
| `media.position`, `media.length` | position et durée de la piste |
| `system.cpu`, `system.ram` | usage en pourcents, entier de 0 à 100 |
| `system.disk[]` | disques fixes : `{ drive, label, usedGb, totalGb, freeGb, percent, ratio }` (`drive` vaut `C:`, `percent` est un entier, `ratio` la proportion 0 à 1 pour `progress`) |
| `system.diskMain` | le disque système (sinon le premier) : mêmes champs ; vide sans disque |
| `system.cpuHistory` | 40 entiers au plus (usage CPU en pourcents), échantillonnés seulement tant qu'une carte visible lit ce chemin |
| `weather.status` | `ok`, `locating`, `error` ou `unconfigured` |
| `weather.source`, `weather.city` | origine (`city` ou `location`) et ville affichée |
| `weather.temp`, `weather.feelsLike`, `weather.high`, `weather.low` | températures arrondies (`high` et `low` : aujourd'hui) |
| `weather.weekLow`, `weather.weekHigh` | minimum et maximum de la semaine (échelle des barres de plage) |
| `weather.condition`, `weather.icon` | libellé et pictogramme |
| `weather.daily[]` | 7 jours au plus : `{ day, icon, max, min, rangeFrom, rangeTo }` ; `rangeFrom` et `rangeTo` (0 à 1) placent min et max sur l'échelle de la semaine |
| `files.recent[]` | 8 fichiers récents au plus : `{ name, path, kind, icon, modified }`, `kind` valant `folder`, `app` ou `file`, `icon` un glyphe de type de fichier, `modified` la date de modification en secondes epoch |
| `files.folders[]` | `{ name, path, icon }` pour Desktop, Downloads, Documents et Pictures |
| `system.peripherals[]` | batterie des périphériques (souris, casque, manette, clavier) déjà filtrée comme dans le dock (appareils masqués ou sans niveau connu exclus, type forcé appliqué) : `{ id, name, kind, icon, percent, charging, approximate, label, state }` (`kind` : `headset`, `gamepad`, `mouse`, `keyboard` ou `other` ; `icon` un nom Material Symbols ; `percent` entier 0 à 100, utilisable comme `bar` d'un `list` ; `label` vaut `82 %` ; `state` « En charge » ou « Sur batterie » traduit). Vide si la fonction est coupée dans les réglages. Le sondage Bluetooth (60 s) ne tourne que tant qu'une carte visible lit ce chemin |
| `system.peripheralCount` | nombre d'appareils de `system.peripherals` (0 si aucun) : les conditions `visibleWhen` n'indexent pas les tableaux, testez `system.peripheralCount > 0` |
| `system.uptime` | durée depuis le démarrage, déjà mise en forme |
| `system.battery`, `system.charging` | niveau en pourcents (vide sans batterie) ; en charge ou non |
| `time.hours`, `time.minutes`, `time.seconds` | heure locale |
| `now` | date et heure actuelles |
| `instance.width`, `instance.height` | taille réelle de la carte |

La météo suit le réglage `city` de l'instance (déclarez un réglage `text` d'identifiant `city`) : vide, la carte utilise la position de Windows (demande `locate` au backend), puis à défaut la ville globale de Winlestia ; sans ville, `weather.status` vaut `unconfigured`.

Filtres (liste fermée) :

| Filtre | Effet |
|---|---|
| `number:n` | nombre avec `n` décimales |
| `currency:EUR` | montant dans la devise (code ISO 4217) |
| `percent:n` | pourcentage avec `n` décimales |
| `date:motif` | date avec un motif (`dddd d MMMM yyyy`, `HH:mm`) ; tout ce qui suit le premier `:` est le motif |
| `upper`, `lower` | majuscules, minuscules |
| `default:valeur` | valeur de repli si le chemin est vide |
| `first`, `last` | premier ou dernier élément d'un tableau |
| `delta` | variation relative entre le premier et le dernier élément d'une série |

Autres écritures de tête d'expression :

- `a ?? b ?? 0` : première valeur non vide (absente ou chaîne vide comptent comme vides) ;
- `fmt(valeur, 'currency')`, `fmt(valeur, 'percent')`, `fmt(valeur, 'number')` : `currency` donne un montant en `$` (0 décimale au-dessus de 1 000, 2 en dessous), `percent` attend une **proportion** (0.0241 donne « +2,4 % »), `number` un nombre groupé. Valeur illisible : texte vide. Exemple : `{{ fmt(state.hover ?? data.market.symbols[state.pair].price, 'currency') }}`.

Aucun autre filtre ni fonction n'existe, et il n'y a **pas de calcul** (ni division, ni addition) : préparez les valeurs dans les données. `system.cpu`, `system.ram` et `system.battery` vont de 0 à 100 alors que `progress` attend 0 à 1 : ne les passez pas tels quels à `progress`. Pour convertir un pourcentage entier en proportion sans calcul, indexez un tableau de données local de 101 valeurs (0, 0.01 ... 1) : `{{ data.niveaux.ratio[system.battery] }}`. Le paquet inclus `winlestia.batterie` fait ainsi. Sans batterie, `system.battery` est vide : testez `system.battery == null` (ou `system.battery >= 0`) dans `visibleWhen`.

### Conditions

`visibleWhen` et `enabledWhen` s'écrivent **sans accolades** : `"settings.source == 'live' && state.mode != 'auteur'"`.

- comparaisons : `==  !=  <  <=  >  >=` ;
- logique : `&&`, `||`, `!`, parenthèses ;
- littéraux : `'texte'`, `"texte"`, `1.5`, `true`, `false`, `null` ;
- valeurs : les chemins de la section 6 (un chemin inconnu vaut `null`, donc faux) ;
- `??` pour une valeur de repli. L'import refuse l'indexation `[...]` dans `visibleWhen` : réservez-la aux gabarits `{{ ... }}` et à `series`.

Une condition invalide est refusée à l'import (`visibleWhen`) ou laisse la source désactivée (`enabledWhen`).

## 7. Actions

Le champ `action` d'un `text`, `image`, `stat` ou d'un conteneur le rend cliquable :

| Action | Effet |
|---|---|
| `{ "type": "setState", "key": "mode", "value": "auteur" }` | modifie une clé d'état déclarée |
| `{ "type": "refresh" }` | rafraîchit les sources réseau, en respectant l'intervalle minimal |
| `{ "type": "openUrl", "url": "https://exemple.com/page" }` | ouvre l'adresse dans le navigateur ; l'hôte doit être dans `permissions.network` ou être celui de `homepage` |
| `{ "type": "open", "path": "{{ ... }}" }` | ouvre un fichier, un dossier ou une application avec le programme associé. L'hôte n'ouvre que les chemins publiés par `files.recent` et `files.folders` ; toute adresse (`https://`, `file:`...) et tout chemin réseau UNC (`\\serveur\partage`) est refusé. `open` et les références `files.*` sont réservées aux paquets intégrés (id commençant par `winlestia.`) : le validateur les refuse dans les autres paquets |
| `{ "type": "openDrive", "drive": "C:" }` | ouvre un disque dans l'Explorateur ; seuls les disques fixes présents dans `system.disk` sont acceptés (lettre suivie de `:`) |
| `{ "type": "openSettings" }` | ouvre les réglages du Winjet |
| `{ "type": "media.playPause" }`, `media.next`, `media.prev` | commande le lecteur multimédia en cours |

## 8. Couleurs

Aucune couleur littérale (`#ff0000`, `rgb(...)`, `hsl(...)`). Une couleur est un **rôle de palette**, qui suit le thème de l'utilisateur :

`accent`, `primary`, `secondary`, `tertiary`, `onSurface`, `onSurfaceVariant`, `positive`, `negative`.

Les propriétés de couleur (`color` sur `chart`) n'acceptent que ces valeurs ; `tone` sur `text` choisit entre `primary`, `secondary` et `accent`.

## 9. Sécurité

- **Contenu = données.** Winlestia n'exécute et ne charge aucun QML, JavaScript, script ni exécutable depuis un paquet. Il n'interprète qu'une liste fermée de conteneurs, de blocs, de filtres et d'actions.
- **Réseau.** Un paquet n'ouvre jamais de connexion lui-même. Seul le service de données de Winlestia appelle les sources `http`, uniquement vers les hôtes déclarés dans `permissions.network`, en HTTPS, au plus un appel en vol par source, avec un intervalle minimal de 60 s, un délai de 10 s et une réponse de 512 Kio au plus. Le dernier résultat est gardé en cache sur disque et resservi si l'appel échoue.
- **Transparence.** L'import affiche le nom, l'auteur déclaré et les hôtes réseau demandés avant l'ajout au bureau.
- **Fichiers.** Aucun chemin absolu, `..`, lien ou nom réservé ; extensions en liste fermée ; limites de taille et de profondeur de la section 1.
- **Pas de secrets.** Le format n'a pas de champ pour une clé d'API ; n'en mettez jamais dans un paquet partagé.

## 10. Versions du format

- Le champ `format` vaut `winjet/1` pour toute la série 1.x du format. Winlestia refuse un paquet dont `format` est inconnu, avec un message qui cite la valeur lue.
- **En v1, un champ inconnu est une erreur** : cela permet d'ajouter des champs plus tard sans que d'anciens paquets changent de sens.
- Les évolutions compatibles (nouvelle valeur d'énumération, nouveau bloc, nouveau filtre) ne sont pas annoncées par un nouveau numéro de format tant qu'elles ne changent pas le sens d'un paquet existant ; elles sont documentées ici avec la version de Winlestia qui les apporte. Un paquet qui les utilise déclare `compatibility.winlestia`.
- Une rupture (changement de sens d'un champ, suppression) introduit **`winjet/2`**, avec sa propre spécification (`FORMAT-v2.md`) et ses propres schémas. Winlestia continuera de lire les paquets `winjet/1` tant que `winjet/2` existe ; les deux formats ne se mélangent pas dans un même paquet.
- La version du paquet (`version`) est indépendante de celle du format : incrémentez-la à chaque publication ; un import d'une version plus récente du même `id` met le paquet à jour.
