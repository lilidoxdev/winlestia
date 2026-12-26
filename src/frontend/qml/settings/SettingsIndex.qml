pragma Singleton
import QtQuick

// Description statique de l'interface des réglages : pages (navigation) et une entrée cherchable par ligne.
// Les composants de ligne lisent titre/description ici (byId), donc recherche et pages ne peuvent jamais diverger.
QtObject {
    id: root

    // group : les entrées d’un même groupe restent ensemble dans la navigation ; les identifiants sont ceux des pages de v25/.
    readonly property var pages: [
        {
            id: "accueil",
            icon: "home",
            group: 0,
            title: qsTr("Accueil"),
            subtitle: qsTr("Clique sur un élément de ton bureau pour le régler.")
        },
        {
            id: "apparence",
            icon: "palette",
            group: 1,
            title: qsTr("Apparence"),
            subtitle: qsTr("Couleurs, verre et mouvement de tout Winlestia.")
        },
        {
            id: "dock",
            icon: "call_to_action",
            group: 1,
            title: qsTr("Dock"),
            subtitle: qsTr("La barre du bas : tes applications et les boutons rapides.")
        },
        {
            id: "panneaux",
            icon: "dashboard",
            group: 1,
            title: qsTr("Panneaux"),
            subtitle: qsTr("Ce qui sort des bords de l’écran quand la souris les touche.")
        },
        {
            id: "ia",
            icon: "smart_toy",
            group: 1,
            title: qsTr("IA"),
            subtitle: qsTr("Tes compagnons : ce que font tes applications IA, d’un coup d’œil.")
        },
        {
            id: "bureau",
            icon: "wallpaper",
            group: 1,
            title: qsTr("Bureau et Winjets"),
            subtitle: qsTr("Ton fond d’écran, et les petits objets posés dessus.")
        },
        {
            id: "fenetres",
            icon: "window",
            group: 1,
            title: qsTr("Fenêtres"),
            subtitle: qsTr("Comment tes applications se placent et se présentent.")
        },
        {
            id: "raccourcis",
            icon: "keyboard",
            group: 2,
            title: qsTr("Raccourcis"),
            subtitle: qsTr("Clique sur le crayon, puis appuie sur les nouvelles touches.")
        },
        {
            id: "son",
            icon: "volume_up",
            group: 2,
            title: qsTr("Son et médias"),
            subtitle: qsTr("Le volume, la musique et la dictée.")
        },
        {
            id: "notifications",
            icon: "notifications",
            group: 2,
            title: qsTr("Notifications"),
            subtitle: qsTr("Les messages qui apparaissent dans le coin de l’écran.")
        },
        {
            id: "telephone",
            icon: "smartphone",
            group: 2,
            title: qsTr("Téléphone"),
            subtitle: qsTr("Échange des fichiers entre ton téléphone et ton PC, par le Wi-Fi.")
        },
        {
            id: "verrouillage",
            icon: "lock",
            group: 2,
            title: qsTr("Verrouillage"),
            subtitle: qsTr("Un écran à tes couleurs quand tu t’absentes.")
        },
        {
            id: "systeme",
            icon: "settings",
            group: 2,
            title: qsTr("Système"),
            subtitle: qsTr("Démarrage, langue, fichiers et mises à jour.")
        }
    ]

    // Anciens identifiants (pages de l’ancienne fenêtre et liens profonds) : page, et rangée ou section à montrer.
    readonly property var aliases: ({
            "personalisation": {page: "apparence"},
            "personnalisation": {page: "apparence"},
            "appearance": {page: "apparence"},
            "interface": {page: "apparence"},
            "docks": {page: "dock"},
            "shortcuts": {page: "raccourcis"},
            "media": {page: "son"},
            "apps": {page: "panneaux"},
            "files": {page: "systeme", row: "filesDefaultHandler"},
            "general": {page: "systeme"},
            "winjets": {page: "bureau"},
            "lock": {page: "verrouillage"},
            "link": {page: "telephone"},
            "social": {page: "panneaux", row: "accounts", open: "accounts"},
            "bookmarks": {page: "panneaux", row: "bookmarksCard"},
            "socialNetworks": {page: "panneaux", row: "accounts", open: "accounts"}
        })

    function pageIndex(id: string): int {
        id = aliases[id]?.page ?? id;
        for (let i = 0; i < pages.length; i++)
            if (pages[i].id === id)
                return i;
        return 0;
    }

    // Destination d’un nom : page, rangée (ou liste de rangées de repli, par objectName), « adv » si elle est dans les Réglages
    // avancés, « open » pour déplier une liste de la page. null si le nom est inconnu.
    function target(name: string): var {
        if (aliases[name] !== undefined)
            return aliases[name];
        if (byId[name] !== undefined)
            return byId[name];
        if (name.startsWith("sc:")) {
            const id = name.slice(3);
            return {page: "raccourcis", row: ["shortcutRow-" + id, "extra-" + id], adv: true};
        }
        if (name.startsWith("net:"))
            return {page: "panneaux", row: ["socialEnable-" + name.slice(4), "accounts"], open: "accounts"};
        return pages.some(p => p.id === name) ? {page: name} : null;
    }

    // page = identifiant dans `pages` ; section = libellé discret de la section contenant la ligne ; row / adv / open : voir target().
    // kw : mots de recherche supplémentaires (français et anglais), jamais affichés.
    readonly property var entries: [
        {
            id: "uiScalePercent",
            page: "apparence",
            row: "uiScalePercentSlider",
            section: qsTr("Interface"),
            label: qsTr("Taille de l’interface"),
            desc: qsTr("Agrandit ou réduit tout le shell ; 100 % suit la taille de l’écran"),
            kw: "interface taille echelle scale zoom dpi texte size ui agrandir"
        },
        {
            id: "theme",
            page: "apparence",
            row: "theme-auto",
            section: qsTr("Couleurs"),
            label: qsTr("Thème"),
            desc: qsTr("Porcelaine est clair, Nuit est sombre, Automatique suit ton fond d’écran."),
            kw: "couleurs mode clair sombre nuit porcelaine automatique fond d’écran wallpaper dark light theme colors"
        },
        {
            id: "customPalette",
            page: "apparence",
            row: "theme-custom",
            section: qsTr("Couleurs"),
            label: qsTr("Ma palette"),
            desc: qsTr("Crée tes propres couleurs avec le thème Personnalisé."),
            kw: "personnalise custom editeur couleurs verre"
        },
        {
            id: "transparency",
            page: "apparence",
            row: "transparencySlider",
            section: qsTr("Couleurs"),
            label: qsTr("Transparence"),
            desc: qsTr("Plus la valeur est haute, plus on voit le fond d’écran à travers les panneaux."),
            kw: "opacite verre glass blur flou transparency opacity"
        },
        {
            id: "glassStyle",
            page: "apparence",
            row: "glass-clair",
            section: qsTr("Couleurs"),
            label: qsTr("Style du verre"),
            desc: qsTr("Choisis la matière des panneaux, du dock et des cartes."),
            kw: "verre style clair givre profond classique glass frosted"
        },
        {
            id: "motion",
            page: "apparence",
            row: "motion",
            section: qsTr("Mouvement"),
            label: qsTr("Animations"),
            desc: qsTr("Choisis la vitesse des mouvements à l’écran."),
            kw: "vitesse transitions mouvement sans rapides motion speed"
        },
        {
            id: "reducedEffects",
            page: "apparence",
            row: "reducedEffects",
            adv: true,
            section: qsTr("Mouvement"),
            label: qsTr("Mode économe"),
            desc: qsTr("Retire le flou et les ombres pour un ordinateur moins puissant."),
            kw: "performance leger economie reduced effects light"
        },
        {
            id: "accentBorders",
            page: "fenetres",
            row: "outline-all",
            section: qsTr("Contours et cadre"),
            label: qsTr("Liseré sur les fenêtres"),
            desc: qsTr("Ajoute un fin contour de couleur autour des fenêtres."),
            kw: "bordure contour fenetre accent border"
        },
        {
            id: "activeBorderOnly",
            page: "fenetres",
            row: "outline-active",
            section: qsTr("Contours et cadre"),
            label: qsTr("Seulement la fenêtre active"),
            desc: qsTr("Le contour n’apparaît que sur la fenêtre au premier plan."),
            kw: "bordure active focus"
        },
        {
            id: "screenFrame",
            page: "apparence",
            row: "screenFrame",
            adv: true,
            section: qsTr("Contours et cadre"),
            label: qsTr("Cadre autour de l’écran"),
            desc: qsTr("Un contour arrondi et coloré autour de ton écran."),
            kw: "bordure ecran frame arrondi"
        },
        {
            id: "frameThickness",
            page: "apparence",
            row: "frameThickness",
            adv: true,
            section: qsTr("Contours et cadre"),
            label: qsTr("Épaisseur du cadre"),
            desc: qsTr("Rend le cadre plus fin ou plus épais."),
            kw: "taille largeur frame thickness"
        },
        {
            id: "desktopLogo",
            page: "bureau",
            row: "desktopLogo",
            section: qsTr("Bureau"),
            label: qsTr("Logo Winlestia"),
            desc: qsTr("Affiche un petit logo discret sur le bureau."),
            kw: "logo marque watermark"
        },
        {
            id: "desktopIndicator",
            page: "bureau",
            row: "desktopIndicator",
            section: qsTr("Bureau"),
            label: qsTr("Repère du bureau"),
            desc: qsTr("Montre des points pour savoir sur quel bureau tu es."),
            kw: "bureaux virtuels desktops pastille indicator"
        },
        {
            id: "quietFullscreen",
            page: "fenetres",
            row: "quietFullscreen",
            section: qsTr("Bureau"),
            label: qsTr("Rester discret en plein écran"),
            desc: qsTr("Cache les indicateurs du shell pendant un film ou un jeu."),
            kw: "plein ecran jeu video quiet fullscreen osd"
        },
        {
            id: "winKeyTarget",
            page: "raccourcis",
            row: "winKey-palette",
            section: qsTr("Bureau"),
            label: qsTr("La touche Windows ouvre"),
            desc: qsTr("Choisis ce que fait un appui sur la touche Windows seule. Les raccourcis avec Windows ne changent pas."),
            kw: "touche windows win start demarrer dashboard tableau de bord dock palette key"
        },
        {
            id: "hoverTabs",
            page: "panneaux",
            row: "hoverTabs",
            section: qsTr("Panneau du haut"),
            label: qsTr("S’ouvrir au passage de la souris"),
            desc: qsTr("Le panneau du haut affiche la page de l'onglet pointé, sans clic."),
            kw: "onglet survol hover tab panneau haut dashboard"
        },
        {
            id: "autoCloseOnLeave",
            page: "panneaux",
            row: "autoCloseOnLeave",
            section: qsTr("Panneau du haut"),
            label: qsTr("Se refermer tout seul"),
            desc: qsTr("Le panneau du haut se ferme dès que la souris le quitte."),
            kw: "fermer sortie souris survol auto close leave panneau haut"
        },
        {
            id: "topActivation",
            page: "panneaux",
            row: "topActivationMargin",
            section: qsTr("Panneau du haut"),
            label: qsTr("Sensibilité du bord"),
            desc: qsTr("Bande en haut de l’écran qui ouvre le panneau quand la souris y passe."),
            kw: "calibrer haut ecran souris survol panneau calibrate hover"
        },
        {
            id: "dockVisible",
            page: "dock",
            row: "dockVisible",
            adv: true,
            section: qsTr("Visibilité"),
            label: qsTr("Afficher le dock"),
            desc: qsTr("Le dock avec les applications ouvertes, au bord bas de l’écran"),
            kw: "dock barre taskbar applications epingle"
        },
        {
            id: "dockLayout",
            page: "dock",
            row: "dockLayoutCard",
            section: qsTr("Barre d’icônes"),
            label: qsTr("Boutons rapides"),
            desc: qsTr("Choisis les boutons de la barre, ceux du tiroir (la flèche de la barre l’ouvre) et leur ordre."),
            kw: "dock barre tiroir icones boutons wifi bluetooth micro avion reveil ordre masquer drawer"
        },
        {
            id: "dockLayoutReset",
            page: "dock",
            row: "dockLayoutReset",
            adv: true,
            section: qsTr("Barre d’icônes"),
            label: qsTr("Rangement d’origine"),
            desc: "",
            kw: "reinitialiser reset defaut dock tiroir barre"
        },
        {
            id: "peripheralBattery",
            page: "dock",
            row: "peripheralBattery",
            adv: true,
            section: qsTr("Barre d’icônes"),
            label: qsTr("Batterie des accessoires"),
            desc: qsTr("Affiche dans le dock le niveau de batterie des appareils connectés"),
            kw: "batterie casque manette souris clavier bluetooth peripheriques niveau pile"
        },
        {
            id: "bookmarksRail",
            page: "panneaux",
            row: "bookmarksRailVisible",
            section: qsTr("Visibilité"),
            label: qsTr("Panneau des favoris (bord gauche)"),
            desc: qsTr("Se déploie quand la souris touche le bord gauche de l’écran"),
            kw: "favoris signets bookmarks rail gauche"
        },
        {
            id: "socialRail",
            page: "panneaux",
            row: "socialRailVisible",
            section: qsTr("Visibilité"),
            label: qsTr("Panneau des réseaux sociaux (bord droit)"),
            desc: qsTr("Se déploie quand la souris touche le bord droit de l’écran"),
            kw: "reseaux sociaux messagerie social rail droite"
        },
        {
            id: "dockAutoHide",
            page: "dock",
            row: "dock-hide",
            section: qsTr("Barre des tâches"),
            label: qsTr("Masquer la barre des tâches"),
            desc: qsTr("Activé : le dock flottant se masque tout seul. Désactivé : barre fixe sur toute la largeur, qui réserve sa place."),
            kw: "taskbar barre dock cacher masquer hide auto fixe static"
        },
        {
            id: "dockFloating",
            page: "dock",
            row: "dock-float",
            section: qsTr("Barre des tâches"),
            label: qsTr("Dock arrondi flottant"),
            desc: qsTr(
                "Avec la barre fixe : un dock arrondi, centré et toujours visible, à la largeur de son contenu, au lieu de la barre "
                + "pleine largeur."),
            kw: "dock flottant arrondi floating rounded barre fixe toujours visible"
        },
        {
            id: "iconSize",
            page: "fenetres",
            row: "iconSize",
            section: qsTr("Barre des tâches"),
            label: qsTr("Taille des aperçus"),
            desc: qsTr("Taille des icônes dans les vues de bureaux et d’applications"),
            kw: "icones vignettes workspace taille size"
        },
        {
            id: "dockScale",
            page: "dock",
            row: "dockScale",
            section: qsTr("Barre des tâches"),
            label: qsTr("Taille du dock"),
            desc: qsTr("Taille de la barre du bas ; elle reste affichée pendant le réglage"),
            kw: "dock barre taskbar taille size echelle scale zoom"
        },
        {
            id: "compagnons",
            page: "ia",
            row: "compagnonsToggle",
            section: qsTr("Compagnons IA"),
            label: qsTr("Compagnons IA"),
            desc: qsTr("Un personnage par application IA au-dessus du dock ouvert, et son robot qui se promène sur le bureau"),
            kw: "ia ai robot mascotte quota codex claude opencode antigravity cursor copilot grok compagnon pixel agent"
        },
        {
            id: "compagnonsPixels",
            page: "ia",
            row: "compagnonsPixels",
            section: qsTr("Compagnons IA"),
            label: qsTr("Personnages du dock"),
            desc: qsTr("Des petits personnages en pixels au-dessus du dock"),
            kw: "pixel pixels personnage mascotte dock ia claude codex"
        },
        {
            id: "compagnonsRobots",
            page: "ia",
            row: "compagnonsRobots",
            section: qsTr("Compagnons IA"),
            label: qsTr("Robots 3D du bureau"),
            desc: qsTr("Ils se promènent sur le bureau et viennent te prévenir"),
            kw: "robot robots 3D bureau mascotte ia claude codex"
        },
        {
            id: "compagnonsPosition",
            page: "ia",
            row: ["compagnonsPosition", "compagnonsToggle"],
            section: qsTr("Compagnons IA"),
            label: qsTr("Place des personnages"),
            desc: qsTr("Glisse-les pour choisir leur place"),
            kw: "position gauche droite centre pixel mascotte dock ia claude codex"
        },
        {
            id: "compagnonsChoix",
            page: "ia",
            row: ["compagnonsChoix", "compagnonsToggle"],
            section: qsTr("Compagnons IA"),
            label: qsTr("Applications suivies"),
            desc: qsTr("Applications IA trouvées sur ce PC ; leur quota est lu en local quand elles le donnent"),
            kw: "ia ai robot mascotte quota codex claude opencode antigravity cursor copilot grok compagnon pixel agent"
        },
        {
            id: "autoTile",
            page: "fenetres",
            row: "place-tiled",
            section: qsTr("Disposition automatique"),
            label: qsTr("Organisation automatique"),
            desc: qsTr("Les fenêtres se partagent chaque écran en tuiles, dans un ordre stable, avec des raccourcis clavier"),
            kw: "tuiles tiling fenetres disposition"
        },
        {
            id: "tileShortcuts",
            page: "fenetres",
            row: "tileShortcuts",
            adv: true,
            section: qsTr("Disposition automatique"),
            label: qsTr("Raccourcis du tuilage"),
            desc: qsTr("Actifs seulement quand l’organisation automatique est activée"),
            kw: "tuilage clavier raccourcis tiling"
        },
        {
            id: "tileExclusions",
            page: "fenetres",
            row: "tileExclusions",
            adv: true,
            section: qsTr("Disposition automatique"),
            label: qsTr("Applications jamais rangées"),
            desc: qsTr("Aucune application exclue"),
            kw: "exclure exception tiling exclusions"
        },
        {
            id: "osd",
            page: "son",
            row: "osd",
            section: qsTr("Affichage à l’écran"),
            label: qsTr("Volume à l’écran"),
            desc: qsTr("Indicateur de volume, luminosité et micro à l’écran"),
            kw: "volume luminosite micro osd on screen"
        },
        {
            id: "pill",
            page: "son",
            row: "pill",
            section: qsTr("Affichage à l’écran"),
            label: qsTr("Musique en haut"),
            desc: qsTr("Musique, volume et luminosité dans une capsule en haut de l’écran"),
            kw: "pilule capsule musique volume luminosite ile dynamique pill bulle son popup notification desactiver"
        },
        {
            id: "lyrics",
            page: "son",
            row: "lyrics",
            section: qsTr("Affichage à l’écran"),
            label: qsTr("Paroles"),
            desc: qsTr("Affiche les paroles synchronisées du morceau en cours. Le titre et l’artiste sont envoyés à lrclib.net."),
            kw: "paroles lyrics chanson musique karaoke lrclib synchronisees"
        },
        {
            id: "dictationEnabled",
            page: "son",
            row: "dictationEnabled",
            section: qsTr("Dictée vocale"),
            label: qsTr("Dictée"),
            desc: qsTr("Transcription locale, sans envoyer ta voix sur Internet"),
            kw: "voix micro dictee dictation speech"
        },
        {
            id: "dictationKey",
            page: "son",
            row: "dictationKey",
            section: qsTr("Dictée vocale"),
            label: qsTr("Touche à maintenir"),
            desc: qsTr("Maintenez la touche pour dicter (français, anglais, espagnol, détection auto)"),
            kw: "touche maintenue push to talk altgr"
        },
        {
            id: "musicEnabled",
            page: "son",
            row: "musicEnabled",
            section: qsTr("Reconnaissance musicale"),
            label: qsTr("Reconnaître la musique"),
            desc: qsTr(
                "Bouton dans la carte Média et raccourci global (Ctrl+Alt+M par défaut) : écoute le son du PC une dizaine de secondes "
                + "et identifie le morceau"),
            kw: "shazam musique chanson titre identifier reconnaitre ecouter morceau"
        },
        {
            id: "musicService",
            page: "son",
            row: "musicService",
            section: qsTr("Reconnaissance musicale"),
            label: qsTr("Service de reconnaissance"),
            desc: qsTr("Shazam par défaut, ou AudD avec ta propre clé. Seule l’empreinte (ou l’extrait pour AudD) est envoyée."),
            kw: "shazam audd service api"
        },
        {
            id: "musicAuddKey",
            page: "son",
            row: ["musicAuddKeyField", "musicService"],
            section: qsTr("Reconnaissance musicale"),
            label: qsTr("Clé AudD"),
            desc: qsTr("Clé personnelle de l’API AudD, chiffrée pour ta session Windows"),
            kw: "audd cle api token jeton"
        },
        {
            id: "musicClearHistory",
            page: "son",
            row: ["musicClearHistory", "musicEnabled"],
            section: qsTr("Reconnaissance musicale"),
            label: qsTr("Historique des morceaux"),
            desc: qsTr("Les derniers morceaux reconnus, gardés sur ce PC"),
            kw: "historique effacer morceaux reconnus"
        },
        {
            id: "bookmarksBrowser",
            page: "panneaux",
            row: "bookmarksBrowser",
            section: qsTr("Favoris"),
            label: qsTr("Navigateur des favoris"),
            desc: qsTr("Le navigateur dont Winlestia lit les favoris"),
            kw: "chrome edge firefox brave signets bookmarks browser"
        },
        {
            id: "bookmarksIconSize",
            page: "panneaux",
            row: "bookmarksIconSize",
            section: qsTr("Favoris"),
            label: qsTr("Taille des icônes"),
            desc: qsTr("Taille des pastilles dans le panneau des favoris ; il reste affiché pendant le réglage"),
            kw: "favoris signets bookmarks icones taille size rail"
        },
        {
            id: "bookmarksUnhide",
            page: "panneaux",
            row: "bookmarksUnhideAll",
            adv: true,
            section: qsTr("Favoris"),
            label: qsTr("Favoris retirés du panneau"),
            desc: qsTr("Ceux retirés de Winlestia uniquement, pas du navigateur"),
            kw: "cache masques retires hidden bookmarks"
        },
        {
            id: "socialBackground",
            page: "panneaux",
            row: "socialBackground",
            adv: true,
            section: qsTr("Réseaux sociaux"),
            label: qsTr("Garder les réseaux actifs en arrière-plan"),
            desc: qsTr("Compteurs de messages à jour, mais plus de mémoire utilisée."),
            kw: "arriere plan memoire compteurs background"
        },
        {
            id: "socialNetworks",
            page: "panneaux",
            row: "accounts",
            open: "accounts",
            section: qsTr("Réseaux sociaux"),
            label: qsTr("Réseaux connectés"),
            desc: qsTr("La connexion se fait toi-même dans la fenêtre du service. Snapchat Web peut être limité."),
            kw: "connexion compte login whatsapp discord instagram messenger telegram snapchat afficher muet deconnecter"
        },
        {
            id: "socialGlobalMute",
            page: "notifications",
            row: "socialGlobalMute",
            section: qsTr("Notifications"),
            label: qsTr("Ne pas me déranger"),
            desc: qsTr("Plus de son ; les compteurs continuent"),
            kw: "sourdine muet silence mute"
        },
        {
            id: "socialSound",
            page: "notifications",
            row: "socialSound",
            section: qsTr("Notifications"),
            label: qsTr("Son de notification"),
            desc: qsTr("Joue un son à chaque nouveau message"),
            kw: "son sound alerte"
        },
        {
            id: "socialVolume",
            page: "notifications",
            row: "socialVolume",
            section: qsTr("Notifications"),
            label: qsTr("Volume"),
            desc: qsTr("Volume du son de notification"),
            kw: "son niveau sound volume tester"
        },
        {
            id: "clipboardHistory",
            page: "systeme",
            row: "clipboardHistory",
            section: qsTr("Presse-papiers"),
            label: qsTr("Garder ce que je copie"),
            desc: qsTr("Garde les éléments copiés pour les recoller"),
            kw: "copier coller clipboard history"
        },
        {
            id: "clipboardImages",
            page: "systeme",
            row: "clipboardImages",
            section: qsTr("Presse-papiers"),
            label: qsTr("Garder aussi les images"),
            desc: qsTr("Ajoute aussi les captures et images à l’historique"),
            kw: "images captures clipboard"
        },
        {
            id: "clipboardLimit",
            page: "systeme",
            row: "clipboardLimit",
            section: qsTr("Presse-papiers"),
            label: qsTr("Nombre d’éléments"),
            desc: qsTr("Nombre maximal d’éléments conservés"),
            kw: "limite nombre elements max limit"
        },
        {
            id: "explorerTheme",
            page: "systeme",
            row: "explorerTheme",
            section: qsTr("Explorateur Windows"),
            label: qsTr("Colorer l’Explorateur Windows"),
            desc: qsTr("Dossiers personnels et sous-dossiers à tes couleurs (aperçu ci-dessus)"),
            kw: "explorer dossiers icones couleurs folders"
        },
        {
            id: "explorerFolders",
            page: "systeme",
            row: ["explorerFolder", "explorerTheme"],
            section: qsTr("Explorateur Windows"),
            label: qsTr("Dossiers personnalisés"),
            desc: qsTr("Ajouter un dossier, ouvrir l’Explorateur ou restaurer les icônes d’origine"),
            kw: "ajouter restaurer ouvrir explorer"
        },
        {
            id: "filesDefaultHandler",
            page: "systeme",
            row: "filesDefaultHandler",
            section: qsTr("Winlestia Fichiers"),
            label: qsTr("Ouvrir mes dossiers avec Winlestia"),
            desc: qsTr("Explorer reste disponible ; désactivable à tout moment"),
            kw: "gestionnaire fichiers defaut handler files"
        },
        {
            id: "filesPreload",
            page: "systeme",
            row: "filesPreload",
            section: qsTr("Winlestia Fichiers"),
            label: qsTr("Ouverture rapide"),
            desc: qsTr("Garde une instance cachée (~70 Mo de mémoire) pour ouvrir les dossiers plus vite ; " +
                       "l’arrêt prend effet au prochain démarrage"),
            kw: "rapide memoire preload"
        },
        {
            id: "linkEnabled",
            page: "telephone",
            row: "linkEnabled",
            section: qsTr("Winlestia Link"),
            label: qsTr("Winlestia Link"),
            desc: qsTr("Android et iPhone : app LocalSend. Rien n’écoute le réseau tant que c’est désactivé"),
            kw: "telephone phone android iphone localsend link"
        },
        {
            id: "linkName",
            page: "telephone",
            row: "linkDeviceName",
            adv: true,
            section: qsTr("Winlestia Link"),
            label: qsTr("Nom du PC"),
            desc: qsTr("Nom affiché sur le téléphone"),
            kw: "nom appareil device name"
        },
        {
            id: "linkInbox",
            page: "telephone",
            row: "linkInbox",
            section: qsTr("Winlestia Link"),
            label: qsTr("Fichiers reçus"),
            desc: qsTr("Les fichiers reçus du téléphone y sont enregistrés"),
            kw: "dossier fichiers recus inbox"
        },
        {
            id: "language",
            page: "systeme",
            row: "language",
            section: qsTr("Langue"),
            label: qsTr("Langue"),
            desc: qsTr("Langue de l’interface de Winlestia"),
            kw: "francais english espanol traduction language idioma"
        },
        {
            id: "autostart",
            page: "systeme",
            row: "autostart",
            section: qsTr("Démarrage"),
            label: qsTr("Lancer avec Windows"),
            desc: qsTr("Winlestia s’ouvre à ta connexion"),
            kw: "demarrage session connexion autostart startup"
        },
        {
            id: "weatherCity",
            page: "systeme",
            row: "weatherCity",
            section: qsTr("Services"),
            label: qsTr("Ville pour la météo"),
            desc: qsTr("Pour la météo du tableau de bord"),
            kw: "meteo weather ville city localisation"
        },
        {
            id: "sensorsStatus",
            page: "systeme",
            row: "sensorsStatus",
            adv: true,
            section: qsTr("Capteur de température"),
            label: qsTr("Capteur de température"),
            desc: qsTr("Service optionnel pour lire la température du processeur"),
            kw: "temperature cpu capteur pawnio service administrateur thermique"
        },
        {
            id: "refreshCatalogue",
            page: "systeme",
            row: "refreshCatalogue",
            adv: true,
            section: qsTr("Services"),
            label: qsTr("Liste des applications"),
            desc: qsTr("Relit les applications installées"),
            kw: "actualiser catalogue refresh installees"
        },
        {
            id: "restore",
            page: "systeme",
            row: "taskbar-visible",
            section: qsTr("Restauration"),
            label: qsTr("Masquer la barre des tâches Windows"),
            desc: qsTr("Désactivé, la barre Windows revient. Activé, Winlestia la masque de nouveau."),
            kw: "secours rescue taskbar restaurer urgence ctrl alt retour arriere"
        },
        {
            id: "about",
            page: "systeme",
            row: "updateCheck",
            section: qsTr("À propos"),
            label: qsTr("À propos de Winlestia"),
            desc: qsTr("Version et dossier des données"),
            kw: "version dossier donnees data folder about"
        },
        {
            id: "update",
            page: "systeme",
            row: "updateCheck",
            section: qsTr("À propos"),
            label: qsTr("Mises à jour"),
            desc: qsTr("Vérifie les versions publiées sur GitHub, uniquement quand vous cliquez"),
            kw: "mise a jour update upgrade version telecharger installer github"
        },
        {
            id: "tutorial",
            page: "systeme",
            row: "tutorial",
            section: qsTr("À propos"),
            label: qsTr("Revoir la visite guidée"),
            desc: qsTr("Une courte présentation de Winlestia, pas à pas"),
            kw: "tutoriel visite guidee aide decouverte premier lancement tour tutorial help onboarding"
        },
        {
            id: "discord",
            page: "systeme",
            row: "discord",
            section: qsTr("À propos"),
            label: qsTr("Communauté Discord"),
            desc: qsTr("Posez vos questions et échangez avec les autres utilisateurs"),
            kw: "discord communaute aide support serveur community help chat"
        },
        {
            id: "winjetsEdit",
            page: "bureau",
            row: "editWinjets",
            section: qsTr("Bureau"),
            label: qsTr("Déplacer et modifier"),
            desc: qsTr("Déplacez, redimensionnez ou retirez les cartes directement sur le bureau."),
            kw: "widgets cartes deplacer edition desktop"
        },
        {
            id: "winjetsRecover",
            page: "bureau",
            row: "recoverWinjets",
            section: qsTr("Bureau"),
            label: qsTr("Tout rassembler"),
            desc: qsTr("Utile après le débranchement d'un écran."),
            kw: "widgets ecran principal recuperer hors ecran"
        },
        {
            id: "winjetsGallery",
            page: "bureau",
            row: "winjetsGallery",
            section: qsTr("Galerie"),
            label: qsTr("Ajouter un Winjet"),
            desc: qsTr("Ajouter une carte au bureau"),
            kw: "widgets ajouter importer zip galerie"
        },
        {
            id: "lockPassword",
            page: "verrouillage",
            row: "passwordEdit",
            section: qsTr("Mot de passe"),
            label: qsTr("Mot de passe"),
            desc: qsTr("Le mot de passe demandé pour déverrouiller le shell"),
            kw: "verrouillage ecran lock password securite"
        },
        {
            id: "lockEnabled",
            page: "verrouillage",
            row: "lockEnabled",
            section: qsTr("Verrouillage"),
            label: qsTr("Écran Winlestia"),
            desc: qsTr("Autorise le raccourci et le verrouillage automatique"),
            kw: "verrouiller ecran lock enable"
        },
        {
            id: "lockIdle",
            page: "verrouillage",
            row: "lockIdle",
            section: qsTr("Verrouillage"),
            label: qsTr("Verrouiller quand je m’absente"),
            desc: qsTr("Verrouille le shell après un temps sans activité"),
            kw: "inactivite minuterie auto idle timeout"
        },
        {
            id: "lockShortcut",
            page: "verrouillage",
            row: "lockShortcutCard",
            section: qsTr("Verrouillage"),
            label: qsTr("Raccourci de verrouillage"),
            desc: qsTr("Combinaison qui verrouille le shell"),
            kw: "raccourci clavier lock shortcut"
        }
    ]

    readonly property var byId: {
        const map = {};
        for (const e of entries)
            map[e.id] = e;
        return map;
    }

    function label(id: string): string {
        return byId[id]?.label ?? "";
    }
    function desc(id: string): string {
        return byId[id]?.desc ?? "";
    }
}
