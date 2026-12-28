# Changelog

Format inspiré de [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/). Les notes de chaque version sont aussi publiées sur la page GitHub Releases. Les entrées 0.9.0 et antérieures sont conservées dans la langue où elles ont été écrites.

## 2.1.1 — 2026-12-28

### Corrections
- L'invitation Discord revient à la fin de la visite guidée, d'où elle avait disparu en 2.1.0, et reprend sa carte sur la dernière page de l'installateur.

## 2.1.0 — 2026-12-26

### Alt+Tab
- Vue « Scène » : la fenêtre choisie en grand sur le fond d'écran flouté, son titre, puis la bande de toutes les fenêtres ; fond et cartes opaques avec tous les styles de verre.
- Alt+Tab ouvre le sélecteur de Winlestia à la place de celui de Windows : miniatures en direct, Maj+Tab, flèches, Suppr, Échap, Ctrl+Alt+Tab pour le garder ouvert.
- Activé par défaut ; réglage « Alt+Tab de Winlestia » sur la page Raccourcis. Windows garde le sien en plein écran, devant une fenêtre élevée et avec AltGr.

### Visite guidée
- Refaite de zéro : une scène plein écran, sans voile ni carte, sous le dock, les rails et le tableau de bord. Tu fais le vrai geste, la visite le reconnaît et explique.
- Plus de lutte pour le premier plan quand un panneau s'ouvre. Si une autre application passe devant, une pastille « Reprendre la visite » apparaît.
- Les fonctions désactivées dans les réglages sont retirées du parcours, et les raccourcis affichés sont les tiens.
- Choix d'un fond parmi quelques vrais fonds, appliqué seulement avec « Utiliser ce fond ».
- Après un verrouillage ou un plein écran, la visite reprend à la même étape. En cas d'erreur, elle ne se relance plus en boucle.

### Réglages
- Refaits en entier : douze pages et un accueil, avec des aperçus dessinés à partir de ton fond d'écran, des vraies icônes et peu de texte. Les options rares sont rangées dans « Avancé ».
- L'éditeur du Dock montre la barre, le tiroir et les boutons cachés, et se règle en glissant.
- La recherche ouvre la bonne page et met la ligne en évidence.

### Compagnons IA
- Compagnons IA : un personnage en pixels par application IA présente sur le PC (Codex, Claude, OpenCode, Antigravity, Cursor, Copilot, Grok), caché derrière le dock ouvert, tête et mains au-dessus de la corbeille, des fichiers et de la recherche. Un clic le fait sortir en entier, un second ouvre son application. Au survol, une bulle donne l'état, ce qui reste du quota sur 5 h et sur la semaine, et l'heure de recharge.
- Robots sur le bureau : le robot de chaque application se promène sur le fond d'écran, à distance des autres, et travaille quand elle travaille. Quand une tâche est finie ou qu'une question attend, il surgit du bord gauche de l'écran, penché, au ras du contour de Winlestia s'il est activé, avec une bulle à sa couleur, puis retourne sur le fond d'écran. Tailles proportionnelles à l'écran. Clic droit sur un personnage : ouvrir l'application, envoyer ou rappeler le robot, ne plus suivre.
- Vie sur le bureau : les robots restent sur le fond d'écran tant qu'on ne les range pas dans le dock. Ils marchent, font du skate, lisent, boivent un café, jouent de la guitare, discutent à deux, se font des passes, partent en montgolfière ou en bateau. Un seul trajet en montgolfière, en bateau ou match à la fois. Les animations s'arrêtent quand une fenêtre les cache, en plein écran et en votre absence. Les robots gardent leurs distances avec les bords de l'écran. Pour en déplacer un : appuyer dessus et bouger la souris ; lâché trop près d'un bord, il revient vers l'intérieur.
- Robots et Winjets : un robot lâché tombe, rebondit et se pose sur le Winjet qu'il rencontre. Il s'y assied au bord, les pieds dans le vide, suit le Winjet déplacé, tombe s'il est retiré, et y revient après un message ou un redémarrage. Lancé contre un bord de l'écran, il rebondit.
- Bulle d'OpenCode : réponses et jetons du jour et sur 7 jours, et heure de retour quand la limite gratuite est atteinte.
- Réglages > IA : activer les compagnons et choisir les applications suivies.

### Corrections
- Petits écrans et grandes échelles d'affichage : panneaux, réglages et widgets prennent la place disponible, sans grand vide ni contenu coupé.
- Tableau de bord, dictée et recherche des réglages : contenu adapté aux petits écrans et aux grandes échelles d'affichage.
- Menu du dock > Arrêter l’application : la confirmation remplace le menu au lieu de s’afficher par-dessus en transparence. Les autres boîtes de confirmation ont un fond opaque.

### Limites
- Alt+Tab ne montre que les fenêtres du bureau virtuel en cours.
- Les quotas sont lus dans les fichiers locaux des applications, sans connexion à un compte. Seuls Codex et Claude les y écrivent ; celui de Claude date du dernier relevé de son application.
- Copilot et Grok : présence seulement. Pour certaines demandes d'autorisation, aucune trace locale ne permet de prévenir.

## 2.0.0 — 2026-12-25

Version majeure après la 1.0.4. L'installateur n'est pas signé : SmartScreen affiche « éditeur inconnu ». La 1.0.4 n'a pas de mise à jour intégrée : téléchargez l'installateur et lancez-le par-dessus l'installation existante.

### Nouveautés

- Winlestia Link : appairage avec un téléphone et envoi de fichiers par l'application LocalSend (Android et iPhone), page de réglages et widget « Téléphone ». Désactivé par défaut.
- Reconnaissance du morceau en cours (bouton du lecteur ou Ctrl+Alt+M) avec historique ; Shazam par défaut, ou AudD avec votre clé.
- Réglages > Général : recherche de mise à jour, au clic seulement. Tant que les versions ne sont pas signées, le bouton « Ouvrir la page officielle » mène à la page des versions, sans rien télécharger.
- Winlestia Fichiers : fenêtre de réglages.

### Installateur

- Installateur refait, `WinlestiaSetup.exe` : installation, rapide ou personnalisée, mise à jour, réparation, retour à une version antérieure et désinstallation.
- Disponible en français, anglais, espagnol et russe.
- Windows 11 64 bits (x64) est exigé et vérifié ; la désinstallation reste possible ailleurs.
- Une mise à jour ratée ou annulée rétablit la version précédente.
- Après une coupure pendant le remplacement des fichiers, l'opération est terminée ou annulée à l'ouverture de session suivante, si le fichier d'installation est toujours là ; sinon, relancez un installateur Winlestia.
- Mode silencieux : `/S`, `/D=` ; codes de sortie dans [docs/INSTALL.md](docs/INSTALL.md).
- L'installateur a été essayé sur un Windows vierge de GitHub : installation, réparation, mise à jour par-dessus une disposition 1.0.4 reconstituée, désinstallation. La mise à jour d'une vraie 1.0.4 et la reprise après redémarrage n'ont pas été essayées.

### Date et heure

- Un clic sur l'horloge du dock ouvre un panneau pour régler la date et l'heure de Windows : heures et minutes, calendrier, « Heure automatique » et accès aux Paramètres Windows. Un second clic le referme. Le tableau de bord ne s'ouvre plus depuis l'horloge.
- Appliquer demande l'autorisation de Windows (une invite par modification) ; aucune tâche ni service élevé n'est installé.
- L'invite d'autorisation de Windows affiche « Windows PowerShell », le programme de Windows qui applique le changement. Si Windows tarde à répondre, le panneau indique « Résultat inconnu ».

### Winlestia Fichiers

- Gestionnaire de fichiers refait : verre et contours V2, menus en verre, icônes de dossiers à la couleur de la palette.
- Page d'accueil (dossiers épinglés et fréquents, fichiers récents), vues en liste, détails, icônes moyennes et grandes, colonnes, regroupement et arborescence.
- Recherche avec filtres, dans le dossier ou avec ses sous-dossiers.
- Aperçu (Alt+P) et détails (Alt+Maj+P), double volet, onglets et plusieurs fenêtres.
- Renommage en série et annulation des opérations. L'annulation vérifie qu'il s'agit bien du même fichier et refuse en cas de doute.
- Les noms qui finissent par un point ou une espace sont refusés pour toute opération : Windows les confond avec le nom sans cette fin. Rien n'est modifié et un message l'explique.
- Les archives .zip s'ouvrent comme des dossiers, en lecture seule ; extrayez les fichiers pour les modifier.
- Les dossiers sont triés à part ; l'option « Mélanger dossiers et fichiers », désactivée par défaut, les mêle aux fichiers.

### Remplacement de l'Explorateur

- Les dossiers, les archives .zip et « Afficher dans le dossier » s'ouvrent dans Winlestia Fichiers (réglage actif par défaut). Un autre programme que vous avez associé aux .zip reste en place.
- Restent à l'Explorateur : le Panneau de configuration, les téléphones et appareils MTP et les boîtes Ouvrir et Enregistrer.
- Le secours (même sans .NET) et `--restore-taskbar` rendent les dossiers à l'Explorateur. L'option est alors désactivée et doit être réactivée à la main dans les Paramètres.

### Ton espace

- Titres de section allégés, sans bandeau ni fond ; ils défilent avec le contenu et se replient aussi au clavier.
- Les applications sont affichées sous un nom plus lisible ; vos renommages restent prioritaires.

### Verre et apparence

- Nouveau verre pour les panneaux, les docks, les menus et les cartes du bureau, calculé à partir du fond d'écran. Quatre styles dans Paramètres > Personnalisation : Profond (par défaut), Givré, Clair et Classique (matière précédente).
- Le verre s'applique au thème Automatique, et au thème Personnalisé quand « Verre transparent » est actif. Au-dessus d'une fenêtre, un panneau montre le fond d'écran flouté, pas la fenêtre.
- Sur un fond clair, les styles Clair et Givré passent l'interface en texte sombre.
- Dock, menus de clic droit, tableau de bord, centre de contrôle, recherche et paramètres redessinés.
- L'explication du curseur « Transparence du verre » correspond à son effet : une valeur haute laisse voir davantage le fond.

### Touche Windows et jeu en plein écran

- La touche Windows seule ouvre par défaut la palette de recherche, y compris en plein écran ; la cible « Dock » garde le dock et « Aucune action » laisse la touche à Windows, plein écran compris. Les préférences restées sur « Tableau de bord » passent une fois à la palette.
- À l'ouverture d'un panneau, le clavier est donné à sa fenêtre, avec quelques nouveaux essais si Windows refuse ; un texte déjà tapé dans la recherche n'est plus effacé.
- Fermer un panneau (Échap, second appui sur Windows, clic en dehors, croix, ou sans rien lancer) rend la main à la fenêtre précédente.
- Échap ferme le dock révélé en plein écran.
- Windows avec un clic ou la molette n'ouvre plus rien au relâchement.
- Si l'interface ne répond pas, la touche Windows reste à Windows.
- Après un verrouillage ou un écran sécurisé, le premier appui sur Windows n'est plus ignoré.
- En plein écran, l'ouverture de la palette ne déclenche plus l'onde de choc ; maintenir le pointeur en haut n'ouvre plus le panneau ni la zone Corbeille, sauf si le mode discret est désactivé.
- En mode silencieux, le carillon social se tait et la demande d'envoi Winlestia Link attend la fin du jeu.
- Un relâchement de la touche Windows dont l'appui n'est pas connu n'ouvre plus la recherche et est transmis à Windows.
- Une demande de réception sans réponse est refusée après 10 minutes, mode silencieux compris ; un appareil disparu est détecté.
- Les raccourcis Winlestia à plusieurs touches avec Windows se déclenchent, et un bouton de souris déjà tenu n'empêche plus la touche Windows d'ouvrir la recherche.
- La touche Windows est relâchée au déverrouillage si elle était restée enfoncée.

### Recherche et finitions

- La recherche tolère les fautes de frappe dans les noms d'applications.
- La recherche propose d'ouvrir les chemins, dossiers `shell:` et adresses Internet saisis, et d'exécuter une commande Windows comme avec Win+R.
- Les commandes de fermeture de session ne sont plus proposées comme programmes à lancer ; « Éteindre » garde sa confirmation.
- Lanceur : Ctrl+Maj+Entrée ouvre en administrateur et le clic droit affiche un menu.
- Dock : un clic sur l'heure ouvre le calendrier, Maj+clic ouvre une nouvelle fenêtre, Ctrl+Maj+clic ouvre en administrateur. Il se parcourt au clavier et affiche une lettre quand une icône manque.
- Météo : après un échec, un clic relance la lecture ; le relevé d'une ville précédente n'est plus affiché.
- Le contenu du verrouillage tient dans sa carte sur les écrans 1366×768 et 1280×720.
- En thème clair, le texte de la vue d'ensemble et du choix du fond reste lisible.
- Les dates suivent la langue choisie ; le nombre de fenêtres s'accorde.
- Dans Espaces, les noms des favoris ne sont plus coupés au milieu d'un mot.
- Presse-papiers, tableau de bord, audio, mixeur, atelier et média : textes coupés et espaces vides corrigés.

### Dock, dictée et raccourcis

- Dock : des fichiers déposés sur une application s'ouvrent avec elle ; une fine zone au bout du dock affiche le bureau, à la souris ou au clavier.
- Dock : les boutons de lumière nocturne et « Ne pas déranger » indiquent qu'ils ouvrent les Paramètres de Windows.
- Dock : un clic rouvre une fenêtre unique déjà réduite.
- Un échec ou un raccourci refusé par Windows est annoncé par un court avis, même panneau fermé.
- Dictée : la taille et l'avancement du téléchargement du modèle sont affichés ; il peut être annulé et repris. Les erreurs sont expliquées.
- Raccourcis à plusieurs touches : ceux qui utilisent une combinaison Windows réservée sont refusés avec une explication ; ceux qui existent déjà sont signalés sans être supprimés.

### Lien téléphone

- Chaque envoi reçu demande confirmation ; le bouton « Accepter » s'active après une demi-seconde.
- Les fichiers reçus portent la marque Internet de Windows. Une réception interrompue ne laisse pas de fichier incomplet sous son nom définitif.
- Les demandes répétées d'un même appareil sont espacées après un refus.

### Bureau et secours

- Après un plantage du moteur, la barre et les icônes Windows sont rétablies puis Winlestia est relancé (3 fois au plus en 10 minutes).
- La barre et les icônes Windows ne sont masquées qu'après la réponse de l'interface.
- Un fichier de préférences illisible au lancement n'est plus remplacé par les réglages par défaut.
- Le raccourci de secours refusé par Windows n'est plus affiché comme actif.
- Le mixeur audio reprend après un redémarrage du service audio de Windows.
- L'icône d'une application qui a planté est retirée de la zone de notification.
- Au repos, les jauges masquées ou qui varient peu ne sont plus animées, ce qui réduit l'usage du processeur.
- Widget Fichiers en petit format : les dossiers s'affichent en lignes, « Téléchargements » n'est plus coupé.
- Réglages en fenêtre étroite : les quatre cartes de thème passent sur deux lignes, « Personnalisé » n'est plus coupé.
- Au repos, le motif animé des cartes Winjets (bloc `dots`) reste fixe ; il avance pendant une lecture ou au survol.
- Au repos, la zone de notification et la corbeille interrogent Windows moins souvent ; l'icône de la corbeille peut mettre jusqu'à dix secondes à suivre un vidage fait hors de Winlestia.
- Le secours du Bureau arrête Winlestia et rend la barre des tâches avant de replacer les icônes, même si Explorer ne répond pas.
- La réservation de la zone de travail est suivie écran par écran et reprend après une suspension.
- Les fenêtres recadrées par le cadre sont rétablies après un arrêt inattendu.
- Le réglage d'origine de la barre des tâches est conservé si Winlestia et son gardien sont tués.
- L'outil de rétablissement de la barre reconnaît la barre de Winlestia.
- Le verre ne repasse plus au premier plan quand une fenêtre bouge.
- Une mise à jour attend que la barre et les icônes du Bureau soient rendues avant de fermer le reste.
- Les icônes du Bureau que vous aviez masquées vous-même ne sont plus réaffichées. Le secours lancé à la main rend celles que Winlestia avait masquées.
- Si les préférences restent illisibles au démarrage, une notification prévient quand des réglages de la session ne peuvent pas être enregistrés.
- Zone de notification : une fenêtre ou un processus réutilisé n'est plus confondu avec le propriétaire d'une icône.
- Les icônes du Bureau et la barre reviennent même si Winlestia est quitté pendant que l'Explorateur redémarre.
- Une interface figée est détectée, puis relancée (3 fois au plus par session).
- Winlestia revient après une fermeture de session annulée.
- L'import de réglages est refusé tant que les préférences n'ont pas pu être lues.

### Verrouillage

- Si l'interface se ferme pendant le verrouillage, Windows prend le relais ; le verrou Winlestia reste tant que Windows n'a pas confirmé.
- Sur l'écran verrouillé, les animations en boucle s'arrêtent après 30 secondes sans souris ni clavier et reprennent à la première activité.
- Sur l'écran verrouillé au repos, les jauges changent de niveau sans animation, au lieu d'en relancer une à chaque relevé.
- Les jauges du verrouillage ne demandent plus une taille de texte nulle pendant leur mise en page.
- Avec plusieurs écrans, les fenêtres de verrouillage ne se disputent plus le clavier : l'écran principal le garde.
- Ctrl+Alt+Retour arrière sur l'écran verrouillé verrouille Windows et rétablit le bureau.

### Consommation

- Le mixeur audio réagit aux notifications de Windows au lieu d'interroger les applications en boucle ; la Pilule ne fait plus tourner le mixeur complet.
- Au repos et pendant la lecture, l'interface ne recalcule que les parties dont les données ont changé.
- Un relevé du processeur ne recalcule plus les Winjets qui n'affichent que les disques.
- Le premier affichage n'attend plus la vérification du démarrage automatique.
- Avec les animations réduites, les GIF du tableau de bord et la jauge de verrouillage ne bougent plus ; le vinyle s'arrête quand la session est verrouillée.
- Le verre suit les fenêtres par événements ; ses minuteurs de 100 et 200 ms sont supprimés et celui de 250 ms devient un contrôle toutes les 2 s. Il s'arrête quand la session Windows est verrouillée.
- Au repos, le moteur ne sonde plus le presse-papiers ni les signaux d'arrêt : il attend les notifications de Windows.
- La zone de travail suit les événements de fenêtres, avec un contrôle toutes les 5 s.
- Le curseur d'un champ de saisie ne clignote plus dans une fenêtre cachée, et le dock ne reconstruit ses icônes de notification que si leur liste change.
- Le moteur n'envoie à l'interface que les sections de l'état qui ont changé.

### Accessibilité

- Les boutons, interrupteurs, curseurs et tuiles se pilotent au clavier, avec un contour de focus et un nom pour les lecteurs d'écran.
- Les curseurs et les tuiles du Centre de contrôle réagissent au survol ; les curseurs inactifs sont grisés.
- Le texte discret utilise un rôle de palette dédié, à au moins 4,5:1 sur les surfaces, en clair et en sombre.
- Le bouton muet des curseurs s'utilise au clavier.
- Le réglage Windows « Effets d'animation » est suivi par l'interface, sans couper le flou ni le verre.

### Corrections

- Fichiers : le copier-coller ne fige plus la fenêtre quand un autre programme tient le presse-papiers, et « Coller » ne reste plus sans effet.
- Fichiers : « Nouveau dossier » ouvre toujours le renommage.
- Winjets : l'horloge et l'agenda suivent la langue de Winlestia.
- Fichiers : rétablir la copie d'un dossier non vide n'échoue plus.
- Fichiers : menu Windows sur plusieurs dossiers et suppression d'un dossier de l'arborescence depuis la Corbeille corrigés.
- Fichiers : le dépôt fonctionne sur le fond d'un dossier vide, et un grand saut dans la liste ne laisse plus de lignes vides.
- En mode édition des widgets, le bouton de suppression a de nouveau sa couleur.
- Paroles : une nouvelle demande faite juste après un échec ne reste plus sur « chargement ».
- Un argument non sérialisable n'arrête plus la communication avec le moteur.
- System.Text.Json 10.0.16 et SQLite 3.53.3 (correctifs de sécurité).
- Presse-papiers : un contenu marqué confidentiel par un gestionnaire de mots de passe n'est plus ajouté à l'historique, même quand une dictée passe par le presse-papiers entre-temps.
- Déploiement : le journal de l'interface garde sa ligne de lancement quand il est renouvelé ; une longue session ne fait plus échouer la vérification.
- Widgets : barres de la météo alignées sur leur ligne, calendrier réparti sur toute la hauteur, noms de dossiers moins souvent coupés, coins de la pochette arrondis dans le lecteur.
- Centre de contrôle : lignes du son et du Wi-Fi centrées et ajustées à leur contenu, à toutes les échelles.
- Un interrupteur éteint se distingue mieux du fond.
- Un réglage refusé par le moteur ne reste plus affiché.
- Demande de synchronisation des favoris, lignes en double des réseaux et heures des fichiers récents.
- Les animations du shell suivent les mêmes durées et courbes.
- Traductions complétées pour les widgets intégrés, l'appairage et les commandes audio ; textes raccourcis ou mis sur deux lignes en russe et en espagnol.

## 1.0.4 — 2026-12-05

### Nouveautés

- Renommage : l'exécutable s'appelle `Winlestia.exe` (avant `Panneaux.Glass.exe`), avec une nouvelle icône pour l'application, l'installateur et les raccourcis. Le Gestionnaire des tâches affiche « Winlestia » et les titres de fenêtres Qt commencent par « Winlestia · » (les filtres acceptent les deux noms).
- Explorateur Files localisé en français, anglais, espagnol et russe (149 clés, 20 fichiers).

### Dock

- Animations revues : entrées, sorties, réordonnancement.
- Clic gauche : premier plan, réduction ou lancement. Clic milieu : nouvelle instance. Maj+clic droit : menu système de la fenêtre.
- Une application qui demande l'attention clignote trois fois, puis reste en couleur tertiaire.
- « Exécuter en administrateur » n'apparaît que pour les applications qui le permettent.
- Épingles reconnues par chemin et arguments, et par AUMID.
- Zone de notification : le réglage est supprimé, elle est toujours active.
- Pilule « Applications en arrière-plan » : trois mini-icônes, compteur « +N » et chevron. Elle ouvre un panneau horizontal au-dessus de la barre ; le dock reste visible tant qu'il est ouvert et le menu clic droit d'une application reste ouvert.
- Icônes de la barre (Wi-Fi, volume, paramètres, alimentation…) et pilule réordonnables par glisser-déposer ; l'ordre est enregistré.
- Croix au survol d'une icône du panneau : arrête l'application après confirmation « Arrêter <nom> ? ». Elle est absente pour les processus système, Explorer, Sécurité Windows, Winlestia, Python et les processus non arrêtables.
- Ancien bouton « running » retiré.

### Panneau notifications

- Panneau du bord droit : Discord, Instagram, Snapchat, WhatsApp, Telegram et Gmail, avec un compteur de non lus par icône.
- Tiroir d'historique : clic pour ouvrir le réseau, retrait d'une notification, « tout effacer ».
- Réordonnancement des réseaux par appui long ou glisser vertical, comme dans le dock ; l'ordre est conservé.
- Clic droit sur une icône : « Ouvrir une fenêtre supplémentaire », « Fermer toutes les fenêtres », « Masquer l'icône ».
- Rail des favoris du navigateur (bord gauche) : ouvrir un favori, choisir le navigateur, masquer un favori, tout réafficher, supprimer dans le navigateur après confirmation.
- Les fenêtres WhatsApp, Snapchat et autres tiennent dans la zone de travail : le bas n'est plus coupé.

### Capture

- Éditeur de capture (Ctrl+F3) reconstruit : sélection d'une fenêtre ou d'une zone, puis édition sur l'écran gelé. Outils : sélection, rectangle, ellipse, ligne, flèche, crayon, surligneur, texte, étape numérotée, pixellisation, projecteur, recadrage (raccourcis V, R, O, L, A, P, H, T, N, B, S, C). Historique d'annulation par geste, rendu identique à l'écran et à l'export en pixels physiques.
- Export : copie vérifiée dans le presse-papiers, PNG, épingle, OCR. Code dans `src/frontend/capture_*.py` et `qml/capture/`.
- Correction : la capture ne reste plus bloquée en modal quand la fenêtre native a disparu.

### Installateur

- Option « Créer un raccourci sur le bureau » (fr, en, es, de), cochée par défaut. Le choix est conservé lors d'une mise à jour ; depuis 1.0.x, elle n'est cochée que si un raccourci existait. La désinstallation retire le raccourci.
- Mise à jour depuis 1.0.x : la tâche planifiée et le raccourci du menu Démarrer pointent vers `Winlestia.exe` ; l'ancien dossier Glass-v5 est sauvegardé.
- La CLI est déplacée dans `Glass-v5\cli\winlestia.exe` (conflit de casse) ; la commande `winlestia` est inchangée et le PATH pointe vers `\cli`.
- Secours Ctrl+Alt+Retour arrière : `SECOURS_BUREAU.exe` reconnaît `Winlestia.exe` et `Panneaux.Glass.exe`, et couvre `%LOCALAPPDATA%\Programs\Winlestia`.
- Les scripts de restauration essaient `Winlestia.exe`, puis `Panneaux.Glass.exe`. Commande de restauration : `Winlestia.exe --restore-taskbar`.

### Correctifs

- Zone de notification : plus d'icônes en double, chaque icône est cliquable, protocole v4, réenregistrement sur `TaskbarCreated` (rapport sur Windows 25H2 avec la 1.0.3).
- Coordonnées des menus correctes en DPI mixte.
- Plus de petites icônes de remplacement en grille dans la barre.
- Le menu clic droit d'une application de la zone ne disparaît plus.
- Glisser de la pilule : la bascule se fait au milieu réel de l'icône voisine.
- Icône pointant vers un PNG absent : écriture atomique, suppression différée de 30 s, un seul rechargement, puis icône neutre.
- Le dock ne prend plus le premier plan ; aucune minuterie tant qu'il est caché.
- Glisser des icônes du panneau notifications : démarrage immédiat, l'icône ne revient plus décalée en bas.

### Connu

- Non vérifié sur un vrai bureau : arrêt réel par la croix, ressenti du glisser, Échap pendant la confirmation.
- Panneau notifications : compteurs figés pendant un glisser ; l'infobulle Snapchat peut rester après le lâcher.
- L'installation depuis une 1.0.3 renommée n'a pas été confirmée à l'écran.
- Les dossiers de données gardent le nom Panneaux ; le dossier d'installation reste Glass-v5.

## 1.0.3 — 2026-11-29

### Nouveautés

- Échelle d'interface proportionnelle à la résolution de l'écran principal (`ui_scale.py`, `Bridge.uiScale`) : panneaux, écran de verrouillage et visite guidée s'adaptent ; 1.0 sur l'écran de référence, bornée entre 0,5 et 2,0.
- Barre fixe pleine largeur : avec « Masquer la barre des tâches » décoché (Réglages > Docks et panneaux), le dock devient une barre qui réserve le bord bas de l'écran. En plein écran, elle redevient le dock flottant.
- Dock : taille réglable de 75 à 150 %. Favoris : taille des pastilles de 32 à 72 px. Le panneau concerné reste affiché pendant le réglage (aperçu en direct).
- Raccourcis : nouvel enregistreur de touches avec détection des conflits et accords à plusieurs touches (par exemple Ctrl+1+2).
- Dock : ordre des applications stable (ordre d'apparition, indépendant du focus) ; zone de notification standard de Windows dans le dock (toujours active) ; listes de raccourcis (jump lists) dans les menus des applications.
- Espace de travail : les programmes lancés, portables compris, y sont ajoutés.
- Favoris : détection des navigateurs et logos dans les réglages.
- Panneau du haut : changement d'onglet au survol et fermeture à la sortie de la souris (deux options de Réglages > Personnalisation). En plein écran, il s'ouvre après un maintien de 0,5 s sur le bord haut.
- Pilule média : déplaçable vers les quatre bords de l'écran.
- Winjets : grille d'édition fixe et centrée.
- Applications : surveillance des paquets MSIX (installation, mise à jour, retrait).
- Démarrage : caches et passe de rendu à blanc (`WINLESTIA_NO_WARMRENDER=1` la désactive), profilage optionnel par `WINLESTIA_PROFILE_STARTUP=1`.
- Écran de verrouillage : mise en page des réglages revue.

### Corrections

- Winjets : cartes invisibles après Win+D ou la sortie du mode édition.
- Réservation du bord de l'écran perdue quand Explorer réinitialise la zone de travail.
- Panneau fermé à tort pendant une saisie, un clic ou un glisser.
- Touche Windows en plein écran : le menu Démarrer natif est refermé et le dock révélé à la place.
- Écran de verrouillage : boucle de liaison dans `LockNotifs`.
- Écran de verrouillage : disposition des boutons des réglages.

## 1.0.2 — 2026-11-22

### Nouveautés

- Visite guidée au premier lancement : affichée au premier démarrage, y compris pour ceux qui mettent à jour sans l'avoir vue, en 14 courtes étapes avec projecteur sur l'élément réel : Commande rapide (Ctrl+F2), onglets du tableau de bord (Tableau de bord, Médias, Performance, Workspaces), dock, batterie des périphériques (casque, manettes, souris, clavier), favoris (bord gauche), notifications et messages (bord droit), dictée vocale (maintenir la touche de dictée, AltGr par défaut), verrouillage (Ctrl+Alt+L) et secours (Ctrl+Alt+Retour arrière), grille des raccourcis, lien Discord. Ignorable à tout moment (Échap) ; rejouable depuis Réglages > Général. Elle ne se relance plus après une mise à jour une fois vue.
- Réglages : les pages Apparence et Interface sont fusionnées en une page « Personnalisation » de cinq sections (Couleurs, Mouvement, Bordures et cadre, Bureau, Panneau du haut) ; chaque option affiche un aperçu en direct tiré de la palette du fond d'écran et une phrase d'aide.
- Réglages > Général : ligne « Communauté Discord ».
- Installateur : carte Discord sur les pages d'accueil et de fin ; il écrit `install-stamp.txt` (mémorisé, sans effet sur l'affichage de la visite).
- Langue russe (interface du shell) ; chaînes restées sans traduction corrigées.
- Commande rapide (Ctrl+F2) : le clic droit sur une icône de la zone de notification ouvre le vrai menu de l'application.
- Touche Windows en jeu plein écran : le dock s'affiche brièvement.

## 1.0.1 — 2026-11-21

Version corrective. L'installateur n'est toujours pas signé (voir 1.0.0 pour SmartScreen et le SHA-256).

### Corrections

- Menu Démarrer : ouverture moins saccadée (mise à jour du verre et de la géométrie limitée à une toutes les 33 ms, recherche des applications différée après l'ouverture, fond de palette sous le menu pendant l'animation).
- Panneaux : fond de palette sous le contenu, les onglets n'apparaissent plus sans fond.
- Pilule média : elle se rétracte quand une fenêtre maximisée est au premier plan sur l'écran, au lieu de recouvrir ses boutons.
- Menu d'alimentation : un seul panneau ouvert à la fois.
- Écran de verrouillage : le bloc d'informations système ne déborde plus.
- Recherche « Applications » : catégories traduites, sections vides masquées, titre vide remplacé par « Autres ».
- Winjets : libellés intégrés traduits en français et en espagnol.

### Améliorations

- Tableau de bord : onglets préchargés hors animation, jauges de performance dessinées en formes vectorielles, visualiseur audio démarré après l'ouverture.
- Profilage des animations de panneaux, activé par `WINLESTIA_PROFILE_PANELS=1` (une ligne par animation dans `frontend.log`).

### Connu

- La première ouverture d'un panneau après le démarrage reste plus lente que les suivantes.

## 1.0.0 — 2026-11-18

Première version stable, après la 0.9.2. L'installateur n'est pas signé : SmartScreen affiche un avertissement. Choisir « Informations complémentaires » puis « Exécuter quand même » (vérifier le SHA-256 publié avec la version).

### Nouveautés

- Winjets : widgets de bureau décrits par un paquet JSON (format `winjet/1`), placés derrière les fenêtres, sans exécution de code de paquet ; import depuis Réglages > Winjets.
- Dix Winjets inclus, qui remplacent le pack PC Widgets : Calendrier, Horloge, Lecteur, Système, Marchés (Yahoo Finance), Stockage, Fichiers, Notes, Agenda (lien ICS) et Météo ; la Batterie reste incluse.
- Winjets : verre « liquid glass v2 » (remplissage fumé, reflet, liseré diagonal, flou selon la taille de la carte).
- Winjets : curseur de transparence par widget, édition par double-clic avec grille et aimantation (Alt pour désactiver).
- Format `winjet/1` étendu : blocs `media`, `visualizer` et `note`, sources `market` et `calendar`, flux `system.*`, `weather.*` et `files.*`, actions `media.*`, `open`, `openDrive` et `locate`.
- Documentation créateur : `docs/winjets/FORMAT-v1.md`, `docs/winjets/MON-PREMIER-WINJET.md`, schémas JSON, gabarit et exemple.
- Centre de contrôle redessiné : pages Wi-Fi, Bluetooth, sortie audio et microphones dans le panneau, mélangeur par application, connexion et déconnexion d'un appareil Bluetooth appairé.
- Dock : largeur qui suit le nombre d'icônes, avec défilement à la molette au-delà de l'écran.
- Dock : indicateur de batterie des périphériques (Bluetooth et XInput), désactivé par défaut (`peripheralBattery`).
- Dock : disposition barre ou tiroir (`dockLayout`) et bascules rapides Wi-Fi, Bluetooth, mode avion, micro et maintien éveillé (`quickToggle`).
- Vue d'ensemble (Win+Alt+Tab, ou Win+Alt+V) : vignettes en direct des fenêtres ouvertes, navigation au clavier, filtre par lettres.
- Pilule en haut de l'écran : lecture en cours avec spectre, changement de piste, volume, luminosité et micro ; réglage « Pilule ».
- Paroles synchronisées du morceau en cours (lrclib.net, cache local), réglage « Paroles ».
- Écran de verrouillage (Ctrl+Alt+L) : mot de passe PBKDF2, verrouillage après inactivité, touches système bloquées.
- Dictée vocale par appui (maintenir AltGr), désactivée par défaut.
- Fenêtre « Applications » du dock : liste en direct avec processeur et mémoire, arrêt en deux clics.
- Rail social (bord droit) : notifications de Discord, Instagram, Snapchat, WhatsApp et Telegram ; historique séparé par jour, ligne retirable, fusion des lignes « N nouveaux messages ».
- Température du processeur via un service de capteurs administrateur facultatif (pilote PawnIO).
- Menu d'alimentation : entrée « Désinstaller Winlestia », avec choix de garder ou d'envoyer à la Corbeille les réglages ; script de repli `installer/Uninstall-Winlestia.ps1`.

### Améliorations

- Palette de commandes : ouverture plus rapide (y compris la première après le démarrage), onde de choc à l'ouverture (réglage `shockwave`), Ctrl+F2 la referme.
- Ouverture des panneaux plus rapide ; première ouverture du Centre de contrôle moins saccadée.
- Fonds d'écran : révélation en cercle, puis glissement des couleurs du shell vers la nouvelle palette.
- Winjets : déplacement et redimensionnement plus fluides, position écrite une seule fois au relâchement.
- Winlestia Fichiers : gestionnaire de fichiers redessiné.
- « Effets allégés » devient « Mode léger » ; « Barre Windows » et « Quitter Winlestia » passent dans le menu d'alimentation.
- Le panneau « Commandes rapides » devient « Centre de contrôle ».
- Dépendances Python verrouillées par hachage (`--require-hashes`) ; intégration continue complétée (longueur de ligne, `dotnet format`, test de fumée de l'installateur).
- Hôte PC Widgets externe retiré ; Espace de travail (Workspace) retiré ; historique du portage condensé dans `docs/history/caelestia-windows.md`.

### Corrections

- Docks : une fenêtre « toujours visible » d'une autre application ne reste plus coincée entre le fond en verre du dock et ses icônes ; outil de diagnostic `tools/zorder_probe.py`.
- Dock : les épingles des applications du Microsoft Store (MSIX) sont enregistrées par AUMID et survivent aux mises à jour et aux redémarrages ; les épingles existantes sont migrées.
- Météo : la ville n'est plus Londres par défaut ; sans ville, la position Windows est utilisée.
- Winlestia Fichiers : plantage au démarrage corrigé (`System.IO.Pipelines 10.0` introuvable) ; un plantage ne rouvre plus d'Explorateur vide.
- Gestionnaire de dossiers : le verbe n'est plus ré-enregistré au démarrage tant qu'un plantage de Fichiers n'a pas été effacé.
- Winjets : couleurs de la barre d'édition, de la grille et des poignées issues de la palette.

### Installation

- Nouvel installeur WPF `WinlestiaSetup.exe` (fr, en, es, de) : choix des fonctions, mise à jour, modification et désinstallation ; modes `--dry-run` et `--screenshots`. Construction : `installer/build-setup.ps1`. `Winlestia.iss` est conservé.
- Désinstallation propre : la barre des tâches est rétablie avant tout, les réglages et données sont gardés ou envoyés à la Corbeille au choix.
- Binaires non signés : SmartScreen avertit. « Informations complémentaires » puis « Exécuter quand même ».

## [0.9.2] - 2026-11-06

### Ajouts

- Éditeur de palette dans les réglages (couleurs personnalisées).
- Page « Raccourcis clavier » : liste de tous les raccourcis globaux ; les raccourcis configurables peuvent être réaffectés (combinaisons réservées par Windows ou en conflit refusées avec explication, changement échoué annulé). Les raccourcis fixes indiquent la raison.
- Win+Alt+S ouvre les Réglages (réaffectable). Autres accès : menu de la zone de notification, `winlestia panel settings`.
- Icônes dans le dock pour les applications empaquetées.
- Mise à jour en direct du catalogue d'applications.
- Dock, panneau des signets et panneau social masquables séparément. Masquer le dock quand il remplace la barre des tâches rend la barre Windows.

### Modifications

- Réglages redessinés en huit pages (Apparence, Interface, Docks et panneaux, Raccourcis clavier, Média et audio, Apps/signets/liens, Fichiers et Windows, Général), avec recherche et colonne de navigation. Textes traduits en anglais et en espagnol.
- Le terminal suit le mode du thème (clair ou sombre).
- Gestionnaire de fichiers redessiné.
- « Ajouter un site web » retiré.
- L'instantané des réglages contient le dossier de données et la version.
- `WINLESTIA_DATA_DIR` est aussi pris en compte par le frontend (langue, météo, miniatures, journaux) et par le cache et les lancements récents du backend.
- L'installateur vérifie l'empreinte du Python téléchargé.

### Corrections

- Dictée vocale : Whisper.net revient sur .NET 8.
- Flèches affichées comme des cases vides dans la liste des raccourcis de mosaïque.
- Un raccourci non enregistré au démarrage était signalé « inchangé » ; l'enregistrement est retenté et le résultat réel affiché.
- Un raccourci Réglages identique à une autre combinaison est remplacé au chargement par la première libre parmi Win+Alt+S, Ctrl+Alt+F10, Ctrl+Alt+F11.
- Dock, signets et panneau social n'étaient plus masqués avant l'arrivée du premier instantané des réglages.

### Interne

- Source unique de la version : `Directory.Build.props`.
- CI : build, tests xUnit et pytest.
- Tests regroupés dans `tests/Winlestia.Tests` (xUnit) et pytest.
- Blocs `catch` vides classés : helper `Safe` et journalisation.
- Auto-tests du gestionnaire de fichiers exclus des builds Release.
- Logique pure du bail de barre des tâches extraite (`TaskbarLeasePolicy`) et testée (bail, repli « toujours visible », décision du gardien).
- Tests xUnit ajoutés (calculatrice, maths de couleur et palettes, options de lancement, mode silencieux, trame du tube de Fichiers, validation de cibles) ; helper `TempDir` à la place des nettoyages `catch { }`.
- CI : couverture coverlet avec résumé et plancher, syntaxe PowerShell de l'installateur, `compileall` Python.
- L'installateur refuse de se compiler sans `AppVersion` (plus de version par défaut codée en dur).
- Plans et journaux d'avancement terminés retirés de `docs/` (le texte de la release reste dans `docs/release-notes-0.9.2.md`, qui résume ce qui précède sans le reprendre).
- Code reformaté (`.editorconfig`, dotnet format, ruff, qmlformat), sans changement de comportement.
- Backend découpé en dossiers ; `frontend.py` découpé.
- Dépendances épinglées (fichiers de verrouillage, `global.json`).

## [0.9.1] - 2026-11-04

### Corrections

- Panneau média et visualiseur (#1) : navigateurs affichés sous un nom lisible, informations de piste relues au changement, position de lecture mise à jour tant que le tableau de bord est visible, visualiseur calé sur le navigateur qui joue (processus enfants compris).
- Rail social (#2) : le tableau de bord se décale de la largeur couverte par le rail et adapte ses volets ; sur une très petite largeur logique, le surplus passe par-dessus.
- Le tableau de bord rouvre sur le dernier onglet utilisé (durée de la session).
- Données utilisateur écrites de façon atomique (préférences, historique du presse-papiers, compteurs sociaux, éléments récents, bail de la barre des tâches, exclusions de la mosaïque, fichiers d'apparence d'Explorer, langue, fonds masqués, ville météo).
- Préférences : un fichier corrompu est conservé en `.corrupt.bak` et les réglages sont restaurés depuis `.bak` ; les valeurs par défaut ne servent que si les deux échouent. Une erreur de lecture transitoire est retentée une fois.
- Les signets n'ouvrent que des adresses `http` et `https`. Le XML de la tâche est écrit dans un dossier privé.

### Modifications

- Installateur en anglais par défaut, avec détection de la langue d'affichage de Windows ; français et espagnol conservés.
- Licence et notices de Caelestia installées avec l'application.
- Projet passé à .NET 10.
- Qualité du code : aucune ligne de plus de 500 caractères ; backend réparti en 12 espaces de noms ; textes français retirés du code (chaînes d'interface dans `Views/Strings.cs` en français, anglais et espagnol, journaux en anglais) ; normaliseur de noms d'applications à table de règles ordonnée ; CSharpier et ruff format ; `.editorconfig` et analyseurs ajoutés.

## [0.9.0] - 2026-10-31

Changes since 0.8.0.

### Added

- **Command line.** `winlestia` drives the running shell from scripts through a named pipe reserved to the current user, with an allow-list of commands and no stop or delete command: `status`, `panel`, `palette`, `desktop`, `wallpaper`, `find`, `brightness`, `visualizer`, `quiet`, `wifi`, `help`. Optional PATH entry at setup.
- **Wi-Fi panel** in the quick controls: network list (name, strength, lock, connected, remembered), connect with password, forget. Uses Native Wifi, scans only while the list is open, never stores or logs the password. Enterprise (802.1X) and hidden networks are not handled; a button opens Windows settings instead.
- **Brightness per display**, external displays included (DDC/CI), in the quick controls and through `winlestia brightness`. Brightness and microphone mute/level also appear in the on-screen indicator (OSD), next to volume.
- **Audio bars** in the dashboard Media panel, from a loopback capture of the default output that runs only while the panel is visible. Nothing is recorded.
- **Fullscreen quiet mode**: when a window covers a whole display, the dock, OSD, audio bars, animations and edge tracking are switched off and timers slow down, then everything returns on exit. Option in Settings (on by default); `winlestia quiet` to test.
- **Wallpaper switcher** (Win+Alt+W, fallback Ctrl+Alt+W): full-screen, live preview, bundled collection of 10 images, add, open and remove images. Per-display targeting with Tab, and a notice when DesktopHut, Wallpaper Engine, Lively or Wallpaper X is running.
- **Command palette** (Ctrl+F2): open windows, about thirty Windows Settings pages, indexed file search with the `>file ` prefix, `>emoji` picker, `>wallpaper` picker, calculator with an operator (including French words and locale decimals), and session actions (shut down, restart, sign out, lock, sleep, hibernate) that ask for confirmation.
- **Settings search** across the six pages by title and description, ignoring case and accents; the result opens the page and highlights the row.
- **Virtual desktops in the dock**: indicator, `+` button to create a desktop, right-click to close one, Win+Ctrl+arrow switching.
- **Automatic tiling** controls: stable order, keyboard focus, swap, resize and float, drag-to-swap, per-application exclusions; dock button to turn it on or off. Still off by default.
- **Accent border**: optional "active window only" mode.
- **"Reduced effects"** switch in the quick controls.
- **Terminal integration** is now optional (unchecked at setup) and reversible.

### Changed

- **Data folder** moved to `%LOCALAPPDATA%\Panneaux`, migrated at first launch. The name is the project's former name and is kept on purpose.
- **Start-up** uses a per-user scheduled task, `WinlestiaShell`, instead of only the Run registry value. The installer still writes the Run value; the first shell start creates the task and then removes the Run value (if the task cannot be created, the Run value stays as a fallback). Desktop icons are re-applied after Explorer events and restarts; the Windows taskbar waits for Explorer if it is not ready.
- **Wallpaper** is applied through the Windows desktop wallpaper interface (system transition, no extra window).
- **Dock**: collapsible group of buttons behind an arrow; windows of elevated programs are listed (activate or close only).
- **Recent applications**: a Start menu shortcut appears in the palette about three seconds after being added; Store apps are re-read when the palette opens if the catalogue is stale; icon extraction is retried a limited number of times.
- **Messengers** load on first opening and are released after being hidden unless background mode is on.
- **Performance**: panels are loaded on first opening then kept, rarely used windows on demand, the terminal and interface palettes are computed in short-lived sub-processes, the clock updates once a minute, ACPI and PDH probes stop after three failures, the Explorer appearance hook is event-driven, pointer and glass sync intervals adapt, and the recycle-bin drop zone loads on the first file drag.
- **Interface**: theme tokens, rounded corners from `Appearance`, spacing tokens in secondary panels, grouped inks; translated interface strings (French, English and Spanish), localized units (GB/MB/KB or Go/Mo/Ko), empty states, display name in the dashboard.
- **Wallpaper collection** replaced by 10 images supplied by the maintainer, shipped as unmodified original files (not re-encoded or resized). They are not covered by the GPL-3.0 licence; rights remain with their owners and their licence has not been established. See `assets/wallpapers/CREDITS.txt`; removal can be requested through a GitHub issue. Existing copies of the previous bundled images are purged on upgrade.
- **Automatic theme glass transparency** now defaults to 5 %. Profiles still holding the old default value are migrated once.
- **Terminal**: translucent dark console background, text and accent from the palette; palette sync differential on restore.
- Session menu actions require confirmation, checked on the backend as well.

### Fixed

- Panel text on bright wallpapers in the Automatic theme: with a dark scheme, the glass tint is denser when the wallpaper is bright so pale text stays legible. Darker wallpapers render as before.
- Desktop indicator refresh, OSD icon and tooltips.
- Settings theme tile read after its delegate was destroyed.
- Wallpaper palette not following a static wallpaper when a live-wallpaper configuration existed.
- Binding loop in the Media panel; missing `shortcutText` slot.
- Start-up log errors.
- Non-breaking space between a value and its unit.
- Setup no longer blocked by messengers still loaded in the background.
- Upgrading no longer aborts while the shell is running.
- The dashboard now shows the display name chosen at install (it used to show the Windows account name).
- Interface strings completed in English and Spanish; the dashboard calendar follows the app language.

### Known limitations

- The installer wizard is in French only.
- English and Spanish are translated for the shell panels; some rarer system-derived labels may still appear in French. The language follows the Windows display language and can be forced with the `language` key (`auto`/`fr`/`en`/`es`) in `%LOCALAPPDATA%\Panneaux\Caelestia\language.json`. Fallback text is French.
- Not tested on a clean machine or VM, nor after a real reboot or sign-in (the scheduled-task launch was tested manually).
- Binaries are **not signed**, so SmartScreen may warn.
- Windows 11 x64 only. Temperature is in Celsius only.
- There is **no notification centre**: only the on-screen indicator and toasts. Windows notifications can be switched off from the tools panel.
- Window preview quality in the dock depends on what each application exposes to Windows.
- Weather: with no city set, your approximate location comes from your IP address through wttr.in; the forecast comes from Open-Meteo. Temperature is in °C only.
- Bundled wallpapers: the 10 images were supplied by the maintainer and are not covered by the GPL-3.0 licence; rights remain with their owners (see `assets/wallpapers/CREDITS.txt`). A rights holder can ask for removal through a GitHub issue.
- Automatic tiling is **off by default**.
- Tested on a real Windows 11 Home machine with a single 3440x1440 display, not on a clean virtual machine. Other display layouts, scalings and Windows editions have had less testing.
- Enterprise (802.1X) and hidden Wi-Fi networks are not handled in the Wi-Fi panel.
- The optional terminal integration prints a welcome banner in French, showing your session and computer names.
- When you confirm a wallpaper in the switcher, the previous wallpaper can flash briefly before the new one appears.
- The wallpaper switcher also lists images from `Pictures\Wallpapers`, `Pictures` and the Windows wallpaper folders, not only the bundled set.
- CPU temperature can show N/A, depending on the hardware.

### What was tested

Tested by hand and by script on one Windows 11 Home machine (single 3440x1440 display), with the installer built from a clean checkout:

| Check | Result |
| --- | --- |
| Install, first start, dock replaces the taskbar | Pass |
| Upgrade from 0.8.0 with the shell running | Pass |
| Main panels open (settings, clipboard, tools, audio, mixer, capture, palette, dashboard) | Pass |
| Theme change and wallpaper-driven palette | Pass |
| Global shortcuts Ctrl+F1, Ctrl+F2, Ctrl+Alt+Space, Ctrl+Alt+W | Pass |
| Autostart task created, launched manually with the shell closed | Pass |
| Taskbar restored after normal close, after a killed process, and by `--restore-taskbar` and Ctrl+Alt+Backspace | Pass |
| Uninstall with the shell running (user profile and wallpaper kept) | Pass |
| Clean machine or VM; real reboot and sign-in | Not run |
| Other display layouts and scalings | Not run |

These tests ran from an MSIX-packaged parent process, which redirects `%LOCALAPPDATA%` writes for its child processes; autostart was exercised from Task Scheduler, outside that redirection.

## 0.8.0 - 2026-10-29

Nouveautés : panneaux social et favoris, palette automatique, page « Tout ton espace », gains de performance. Correctifs : onglets des Préférences défilants, badge WhatsApp, température CPU, masquage du dock, icône Ethernet, icône Fichiers dans le dock, aperçu des fenêtres au survol. Détail : page GitHub Releases (v0.8.0).

## 0.7.6 - date non relevée

- Réorganisation automatique animée sur 240 ms avec ralentissement progressif. Le minuteur d’animation s’arrête au repos ; aucun hook de souris permanent. Une manipulation, une réduction ou un agrandissement interrompt le mouvement concerné.
- Arrondis des fenêtres agrandies alignés sur leur surface visible DWM. Le découpage est réappliqué si une application le réinitialise, puis restauré au retour en fenêtre. Les vidéos et jeux en plein écran réel restent exclus.
- Logo du Bureau agrandi (116 px au lieu de 76 px, transparence et clics traversants conservés).
- Organisation automatique désactivée par défaut pour les nouvelles préférences. Les choix déjà enregistrés sont conservés.

Validation : tests natifs sur dix fenêtres dédiées (ouverture, réduction, restauration, fermeture, agrandissement, retour aux positions originales), partitions sur coordonnées négatives, réparation d’une région effacée par l’application, tests QML du logo et des interactions, 32 tests Python. Compilation autonome et installeur reconstruits.

Limites : le rendu des transitions dépend de la vitesse de redessin des applications. Les fenêtres protégées ou exécutées avec des privilèges supérieurs peuvent refuser un déplacement ou un découpage ; aucun résultat universel n’est garanti.

## 0.7.5 - date non relevée (organisation automatique du bureau)

### Mosaïque
Les fenetres redimensionnables se repartissent automatiquement dans la zone de travail de chaque moniteur, avec espacement et ordre stables. L'ouverture, la fermeture, la reduction et la restauration recalculent les emplacements. La disposition est activee par defaut ; un interrupteur dans Personnaliser > Bureau permet de la desactiver.

Le double-clic sur la barre de titre conserve l'agrandissement Windows. Tant qu'une fenetre geree est agrandie, sa disposition est preservee ; le bouton Restaurer permet de reprendre la mosaique. Une nouvelle application peut reouvrir la disposition partagee. Les jeux et videos qui couvrent vraiment un moniteur sont exclus du placement.

Les positions d'origine sont memorisees et restaurees a la desactivation ou a la fermeture normale pour les fenetres encore a leur emplacement gere. Les deplacements manuels, les fenetres reduites ou agrandies ne sont pas annules de force. Les boites de dialogue, outils flottants, fenetres fixes, bureaux virtuels masques et interfaces Winlestia sont exclus.

### Logo
Logo fourni affiche en blanc discret dans le coin superieur gauche de chaque ecran. Option Logo Winlestia, desactivee par defaut. Fond transparent, aucun clic intercepte, opacite attenuee suivant le verre. Masque en plein ecran et pendant les captures/pipette.

### Fluidite et limites
Detection legere toutes les 700 ms, sans hook souris global. Les placements qui ne changent pas ne sont pas reappliques ; un glisser-deposer en cours n'est pas interrompu. Les fenetres soumises a une taille minimale ne sont pas redimensionnees en boucle.

Le nombre gere simultanement est borne selon la taille du moniteur, jusqu'a 16 fenetres recentes par ecran. Les applications imposant de grandes tailles minimales ou un niveau d'administration superieur peuvent refuser un placement ; une organisation parfaite de toutes les applications Windows ne peut pas etre garantie. La restauration en cas de terminaison forcee du processus n'est pas garantie.

### Verification
Fixture native isolee : 3, 4 puis 10 vraies fenetres sans chevauchement, agrandir/restaurer, reduire/restaurer, fermer/reorganiser et restauration des positions initiales. Partitionnement de 1 a 16 cases avec coordonnees negatives. 30 cycles stables moyens sous 25 ms sur la machine de test ; ce n'est pas une mesure du PC du collegue.

Tests QML : logo visible, transparent aux clics et masque en plein ecran ; regressions grille et menus, plein ecran et DPI mixtes. Editeur de palette/raccourcis et 32 tests Python de regression passes. Aucun autre logiciel du bureau n'a ete deplace par la fixture : sa source ne contient que les fenetres de test.

## 0.7.0 - date non relevée (theme personnalise)

Quatrieme theme Personnalise, en plus de Porcelaine, Nuit et Automatique. Le studio reprend les cartes, arrondis et typographie du panneau Personnaliser.

- Cinq couleurs : fond, texte, principal, secondaire et troisieme accent. Les surfaces, contours et couleurs de contraste des boutons sont derives de ces roles. Palette initiale inspiree de Porcelaine.
- Roue HSV avec luminosite, saisie hexadecimale #RRGGBB et apercu avant application.
- Pipette d'ecran : interface masquee pendant l'echantillonnage d'un pixel ; clic intercepte temporairement sur un fil Windows dedie, sans hook permanent ni enregistrement d'image. Echap ou clic droit annule. Le hook est retire a la fin et a la fermeture.
- Verre optionnel : desactive, le fond choisi est opaque et le curseur disparait ; active, un curseur regle sa transparence. Le cadre, le dashboard et le dock utilisent les memes roles et le meme materiau.
- Couleurs et transparence personnalisees sauvegardees. Annuler l'editeur ne sauvegarde pas le brouillon. Le theme Automatique conserve son propre reglage de verre.
- Les terminaux reprennent la palette personnalisee ; Windows Terminal adapte aussi son opacite et son effet acrylique. Le mode allege conserve son comportement pour les configurations modestes.

Tests : palette et validation hexadecimale, roue/editeur QML sans erreur, modes opaque/verre, selection et annulation d'un pixel deterministe, persistance native des cinq roles et du verre, 32 regressions Python, import du service terminal et cycle de vie reel du hook temporaire dans le runtime embarque. Capture du studio inspectee. Les couleurs visibles peuvent dependre de la gestion HDR du bureau ; le rendu sur le second PC reste a tester.

## 0.6.5.2 - date non relevée

### Personnaliser
Refonte inspiree des composants, arrondis et couleurs de Caelestia : https://github.com/caelestia-dots/shell . Trois cartes Apparence / Bureau / Au quotidien, apercus de themes, interrupteurs, langues compactes et hierarchie typographique. Le selecteur d'animations est retire. La detection superieure dispose d'un bouton Calibrer unique ; aucun curseur redondant dans les parametres.

### Applications
Les onglets En cours / Arriere-plan utilisent une grille d'icones avec noms au survol. Clic gauche ou droit ouvre les actions. Les fermetures et arrets avec confirmation reviennent a la grille, dans le meme onglet, sans fermer le panneau. Retour et Echap restent disponibles. Le clic exterieur ferme le panneau ; aucun hook souris global n'est ajoute.

### Plein ecran
Le dock devient une capsule flottante complete quand son ecran accueille un vrai plein ecran. Le dessin, le verre et le masque de clic utilisent la meme forme detachee. Le cadre reste masque lorsque le dock ou son menu prend le focus.

La detection utilise les coordonnees physiques et le nom du moniteur Windows, sans multiplication des origines Qt par un facteur DPI. Une video plein ecran peut etre reconnue meme si le navigateur conserve son etat maximise. Une fenetre simplement maximisee avec barre de titre reste distincte. Le clip arrondi impose aux fenetres maximisees est retire lorsque leur client couvre le moniteur entier ; retour a l'arrondi a la sortie.

### Verification
32 tests Python de geometrie/recherche ; tests QML dans le runtime embarque : grille, clic droit, confirmation, maintien du panneau, clic exterieur, bouton de calibration, cadre masque, capsule et cas de DPI melanges simule ; fixture native : arrondis/restauration, epingles, recents. Aucune erreur QML sur ces parcours. Une capture du nouveau panneau a ete inspectee.

Le cas Firefox/Chrome du second PC reste a retester sur cette machine ; les tests locaux et simules ne couvrent pas toutes les versions de pilotes ou tous les lecteurs video. Les terminaux ne sont pas modifies par cette version.

## 0.6.5.1 - date non relevée

- Reparation de l'installation du theme PowerShell : Set-ExecutionPolicy pouvait modifier CurrentUser puis signaler ExecutionPolicyOverride a cause de la politique du processus du setup. Le helper verifie maintenant la valeur relue et accepte uniquement une modification effectivement reussie. Les restrictions de groupe restent respectees.
- Le theme CMD/PowerShell est inclus automatiquement, y compris lors d'une mise a jour ayant conserve une ancienne liste de taches.
- Synchronisation initiale de la palette avant le lancement du worker ; arret de l'ancien worker enregistre ; mutex propre au dossier d'installation. Les fichiers de couleurs sont publies meme si Windows Terminal n'a pas encore de configuration.
- Windows Terminal nouvellement initialise : ajout du schema Winlestia manquant et activation de son apparence. Les editions Preview sont aussi detectees. Le CMD classique utilise les couleurs RVB du theme ; Windows Terminal conserve ses couleurs indexees adaptatives.
- Ctrl+F2 : extraction des icones des applications et fichiers/dossiers recents, et demande de chargement des la creation des lignes.
- Echecs d'installation : stderr du helper est conserve dans install-result.json pour un diagnostic exploitable.

### Verification

PowerShell 5.1 interactif dans un vrai pseudo-terminal : logo ASCII, panneau systeme et prompt affiches, couleur rouge RVB verifiee, fermeture propre. Test reproduisant ExecutionPolicyOverride avec changement applique, puis restauration de la valeur precedente. Tests de palettes rouge/bleue et de configuration Terminal neuve ; test d'import du worker avec le Python embarque ; installation/reinstallation/restauration isolees ; regressions QML sans erreur.

Le rendu du fond transparent exige un hote compatible tel que Windows Terminal. Une strategie d'entreprise interdisant les profils non signes doit etre geree par son administrateur. Le PC du collegue reste a retester ; les tests locaux ne constituent pas une verification sur cette machine.

## 0.6.5 - date non relevée (correctifs et audit)

### Correctifs
- Raccourcis : fenetre independante, panneau principal masque, combinaison affichee pendant la saisie, validation backend, fermeture automatique uniquement apres succes et libelle synchronise. Echap annule.
- Langues : quatre cartes graphiques Windows/France/Royaume-Uni/Espagne, assets SVG locaux, selection persistante.
- Icones Workspace : demandes a la demande avec coalescence et nouvelles tentatives ; les images vectorielles de secours sont aussi rendues pour Qt ; encodage PNG hors du fil de saisie.
- Recents : applications observees au premier plan et raccourcis Windows Recent sont fusionnes par horodatage UTC ; dernier acces conserve, ordre decroissant, historique local borne. La collecte commence avec Winlestia et ne reconstitue pas un historique Windows absent ou desactive.
- Terminal : installation du profil accompagnee de RemoteSigned pour le compte courant lorsque necessaire, ancienne valeur sauvegardee puis restauree a la desinstallation. CMD lance son helper avec une politique limitee au processus. Les strategies imposees par une organisation restent prioritaires et sont signalees. Les settings Windows Terminal avec commentaires/virgules finales sont acceptes.
- Mise a jour/desinstallation : fermeture propre, puis nettoyage des seuls processus frontend/theme du dossier installe. Suppression du taskkill global par nom : les autres installations et applications Python restent intactes.

### Audit des performances
Defauts identifies : enumeration de tous les processus sur le dispatcher du dock ; icones demandees uniquement pour les favoris/dock ; encodeur d'images sur le dispatcher ; arret force du backend pouvant laisser son frontend orphelin ; listes recentes concatenees sans tri commun.

Corrections : inventaire des processus uniquement a l'ouverture du panneau dedie, sur une tache de fond ; un seul worker STA pour les recents, cache des liens et file bornee ; pas de Shell COM dans les requetes d'etat ; ecriture des icones en arriere-plan ; nettoyage du cycle de vie.

Mode allege automatique jusqu'a 8 Gio de memoire disponible pour le runtime, reglable dans Personnalisation : flou natif desactive, transparence conservee, sondes materielles moins frequentes. Le test sur le PC du collegue reste necessaire : aucune mesure sur cette machine n'est disponible et aucune garantie de fluidite universelle n'est annoncee.

### Verifications
- 32 tests Python de geometrie, recherche et palettes.
- QML du runtime embarque : popup seul, touche Ctrl+K capturee, succes simule, retour aux parametres/libelle, demandes d'icones coalescees, quatre cartes de langue ; aucune erreur QML.
- Fixture native : arrondis/restauration, ordre des epingles, recents mixtes tries et dedupliques.
- Capture audio : FFT variable et isolation du processus validees avec signal de test.
- Installation terminal isolee : profils, chemins portables, CMD AutoRun, reinstal idempotente, restauration, JSON avec commentaires ; banner reel lance sous environnement Restricted avec son option de processus.
- Nettoyage reel sur deux processus factices : seul le processus du dossier choisi est arrete.

Les dialogues secondaires herites ne sont pas tous traduits. L'estimation de ville reste reseau/IP. Les tests automatises ne remplacent pas une ouverture de session Windows ni l'essai sur la petite configuration.

Reference des politiques PowerShell : https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_execution_policies/

## 0.6.0 - date non relevée

La numerotation passe de 9.5.0 a 0.6.0 ; le setup accepte la mise a jour avec le meme identifiant.

- Spectre FFT dynamique a 48 bandes : capture WASAPI du processus du lecteur et de ses enfants, sans repli sur le son global. Analyse en memoire, aucun enregistrement. Test reel avec signal sinusoidal et processus exclu reussi.
- Menu alimentation : cartes avec icones, confirmation, position au-dessus du dock.
- Fluidite : retrait du hook souris global de fermeture des panneaux, remplacement par detection des transitions de boutons ; suppression des abonnements globaux bruyants aux changements de position/etat ; cadence du mixeur reduite. Le ralentissement du PC du collegue reste a confirmer sur cette machine, sa cause exacte n'est pas prouvee.
- Langues : detection de la langue d'affichage Windows (FR/EN/ES, anglais sinon), choix manuel persistant dans Personnalisation et premier catalogue de traduction de l'interface principale. Certains libelles secondaires et dialogues Windows/herites restent dans leur langue initiale ; la couverture n'est pas encore exhaustive.
- Meteo : en absence de ville manuelle, estimation de ville par adresse IP (wttr.in), puis meteo Open-Meteo. Ce n'est pas une localisation GPS ; VPN/reseau peuvent affecter la ville.
- Ctrl+F2 : raccourcis recents du dossier Windows Recent en tete ; applications observees au premier plan depuis le lancement sont aussi prises en compte. Les historiques Windows desactives/proteges ne sont pas contournes.
- Calibration : bouton Calibrer dans Personnalisation, panneau principal masque, reglage isole et ligne rouge non interactive sur l'ecran. Valider avec la coche ; Echap annule.

Tests : 32 tests Python ; runtime QML/menus sans erreur ; FFT/isolation native ; choix/persistance des langues et ordre recent d'abord. Le PC du collegue et une vraie ouverture de session restent a tester.

Implementation WASAPI : https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/

## 9.5.0 - date non relevée

- L'installateur embarque le theme CMD/PowerShell et propose son installation. Profils interactifs, ASCII Winlestia, Clink, couleurs, verre Windows Terminal et adaptation au fond d'ecran. Les reglages existants sont sauvegardes. Les sessions elevees du meme compte utilisent les memes profils.
- Media : bouton volume cible a la place du bouton de deplacement ; pochette tournante pendant la lecture, angle conserve en pause.
- Le visualiseur utilise le niveau des sessions audio du lecteur selectionne, sans repli sur la sortie globale. C'est un indicateur d'amplitude, pas une analyse FFT par frequence. Le volume d'un navigateur concerne ses sessions, pas un onglet individuel.
- Dock : separation des groupes epingles/ouverts, deplacement des epingles par glissement, largeur reglable au bord droit et centrage conserve.
- Applications : onglets en cours/arriere-plan ; executables accessibles de la session, groupes par chemin. Les processus proteges ou inaccessibles ne sont pas listes.
- Alimentation : veille, redemarrage et arret avec confirmation.
- Reglages : hauteur de detection du bord superieur de 0 a 160 pixels, persistante.
- Fenetres maximisees : decoupe arrondie dans la zone de travail ; region precedente restauree au retour en mode normal ou a la fermeture du shell. Les pleins ecrans exclusifs restent geres par leur application.
- Curseurs : protection des valeurs choisies contre les retours d'etat anciens pendant les commandes audio et luminosite.
- Mise a jour : conservation du catalogue et des preferences backend ; correctif Explorer 9.4 conserve.

### Verification

32 tests Python ; chargement QML et menus avec etat de test ; protection contre etat obsolete ; installation/restauration terminal dans un environnement isole ; fixture native pour arrondis et ordre des epingles ; verification Core Audio avec session silencieuse dediee. Aucune commande d'arret, redemarrage ou veille n'est executee par ces tests. Le demarrage de session Windows et un second ordinateur restent a tester manuellement.

Le setup est gratuit, Windows 11 x64. Le depot reste prive : les testeurs doivent disposer d'un acces GitHub.

