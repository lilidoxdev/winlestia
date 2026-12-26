# Réglages 2.5 : fenêtre branchée dans l’application

Racine : `src/frontend/qml/settings/v25/SettingsRoot.qml` (`go(id)`, `close()`). Tests : `tests/test_reglages_v25.py`.
Traductions fusionnées dans `src/frontend/i18n/` (source : `docs/reglages-2.5-i18n.json`).

## Correspondance ancien réglage → nouvelle page

« Av. » = dans « Réglages avancés ». La colonne clé donne la préférence ou l'action du pont, inchangée.

| Ancien (rowId) | Clé / action | Nouvelle page |
|---|---|---|
| uiScalePercent | uiScalePercent | Apparence |
| theme | theme | Apparence, styles de l'Accueil |
| customPalette | éditeur existant (host.openCustomEditor) | Apparence |
| transparency | glassOpacity / customGlassOpacity | Apparence |
| glassStyle | glassStyle | Apparence, styles |
| motion | motion | Apparence, styles |
| reducedEffects | reducedEffects | Apparence (Av.) |
| screenFrame, frameThickness | screenFrame, frameThickness | Apparence (Av.) |
| accentBorders, activeBorderOnly | accentBorders, activeBorderOnly | Fenêtres (accentBorders aussi dans les styles) |
| iconSize | iconSize | Fenêtres |
| autoTile | autoTile | Fenêtres |
| tileShortcuts, tileExclusions | liste, tileExclusionRemove | Fenêtres (Av.) |
| quietFullscreen | quietFullscreen | Fenêtres |
| dockAutoHide, dockFloating, dockScale | idem | Dock |
| compagnons, compagnonsChoix | Compagnons.setEnabled, setActive | IA |
| compagnonsPixels, compagnonsRobots | Compagnons.setPixels, setRobots | IA |
| compagnonsPosition | Compagnons.previewPosition, setPosition | IA |
| dockLayout, dockLayoutReset | dockLayout | Dock (rétablissement en Av.) |
| dockVisible | dockVisible | Dock (Av.) |
| restore (masquer la barre Windows) | replaceTaskbar | Système et Dock (Av.) |
| peripheralBattery, peripheralList | peripheralBattery, peripheralKind, peripheralVisibility, peripheralsRefresh | Dock (Av.) |
| bookmarksRail, socialRail | bookmarksRailVisible, socialRailVisible | Panneaux |
| hoverTabs, autoCloseOnLeave, topActivation | hoverTabs, autoCloseOnLeave, topActivationMargin | Panneaux |
| bookmarksBrowser, bookmarksIconSize | idem | Panneaux |
| bookmarksUnhide | bookmarksUnhideAll | Panneaux (Av.) |
| socialNetworks | socialEnable, socialLogin, socialOpen, socialMute, socialLogout | Panneaux (« Gérer les comptes ») |
| socialBackground | socialBackground | Panneaux (Av.) |
| socialGlobalMute, socialSound, socialVolume | idem (+ socialTestSound) | Notifications |
| desktopLogo, desktopIndicator | idem | Bureau et Winjets |
| winjetsEdit, winjetsRecover, winjetsGallery | Bridge.winjets.setEditMode, recoverAll | Bureau et Winjets |
| (PageWinjets : ajout, ZIP, instances) | Bridge.winjets.* | Bureau et Winjets (galerie et désinstallation par « Tout voir » ; ZIP et Winjets posés en Av.) |
| winKeyTarget | winKeyTarget | Raccourcis |
| sc:&lt;id> (raccourcis) | éditeur existant, shortcut-reset | Raccourcis (configurables en cartes ; rangement, secours, dictée et panneau en Av.) |
| osd, pill, lyrics | idem | Son et médias |
| musicEnabled, musicService, musicAuddKey, musicClearHistory | music.enabled, music.service, music.auddKey, musicClearHistory | Son et médias |
| dictationEnabled, dictationKey | idem (+ dictationCancelDownload) | Son et médias |
| linkEnabled, linkName, linkInbox | linkSetEnabled, link.deviceName (Av.), link.inbox | Téléphone |
| (PageLink : appareils, réseau) | linkUnpair, linkOpenInbox, Bridge.linkTools.* | Téléphone |
| lockEnabled, lockIdle, lockIdleTime, lockNow | lockSettings, lockNow | Verrouillage |
| lockPassword, lockCurrent, lockNew, lockConfirm | lockSetPassword | Verrouillage |
| lockShortcut | lecture seule | Verrouillage, Raccourcis |
| language, autostart, weatherCity | idem | Système |
| filesDefaultHandler, filesPreload | idem | Système |
| explorerTheme, explorerFolders | explorerTheme, explorerFolder/Open/Restore | Système |
| clipboardHistory, clipboardImages, clipboardLimit | idem | Système |
| sensorsStatus, sensorsConsent | sensorsInstall, sensorsRemove | Système (Av.) |
| refreshCatalogue | refreshCatalogue | Système (Av.) |
| about, update, updateConfirm, tutorial, discord | checkUpdate, installUpdate | Système (about : version seule) |

## Réglages sans place ou sans équivalent

- Aucun rowId actuel n'est sans place.
- Le chemin du dossier de données (rangée « about ») n'est plus affiché : le pont n'a pas d'action pour l'ouvrir.
- Champs de `Preferences.cs` sans ligne dans les pages actuelles (customGlass, dockWidth, pillEdge, pillPos, railSide,
  homeScope, anciens réglages de mise en page) : rien d'ajouté.
- « En haut » (tableau de bord) n'a pas de clé : carte sans interrupteur.
- Favoris : ni réordonnancement ni ajout dans le pont, le texte « Glisse-les » de la maquette est remplacé.
- Aucune action « tout remettre à zéro » n'existe : non inventée.

## Remise par défaut

Valeurs de `Preferences.cs`, listées dans `v25/Defaults.js`. Non remis : mots de passe, clés, comptes, appareils, favoris,
Winjets, `tileExclusions`. Pas de bouton sur Accueil et Système.

- `glassStyle` vaut "" par défaut dans le backend, refusé par son gestionnaire : la remise envoie "profond".
- `reducedEffects` (automatique par défaut) n'est pas remis : le gestionnaire n'accepte qu'un booléen.
- `socialVolume` vaut 60 dans le backend ; `PageApps.qml` et le repli de `bridge.py` affichent 70.
- D'autres replis QML des pages actuelles diffèrent du backend (filesDefaultHandler, filesPreload, clipboardHistory,
  socialBackground, peripheralBattery). v25 reprend le backend pour les remises.

## Intégration

- `ShellPreferences.qml` affiche `v25/SettingsRoot.qml` (propriété `embedded` : surface et verre du panneau).
- Liens profonds et recherche : `SettingsIndex.target(nom)` puis `SettingsRoot.openSection(nom)`.
- Les anciennes pages restent dans le dépôt mais ne sont plus affichées.
