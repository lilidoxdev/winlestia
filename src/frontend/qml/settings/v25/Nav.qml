import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import ".."
import "../../qs/components/controls/keys.js" as KeyNav

// Navigation de gauche : recherche (pages puis réglages), Accueil, deux groupes.
Item {
    id: nav

    property string current
    signal chosen(string id)
    signal resultChosen(string id)
    readonly property alias query: field.text
    readonly property var entries: [
        {id: "accueil", icon: "home", label: qsTr("Accueil"), group: "", words: qsTr("styles fond d’écran")},
        {id: "apparence", icon: "palette", label: qsTr("Apparence"), group: "see",
            words: qsTr("thème couleurs verre transparence taille animations cadre économe")},
        {id: "dock", icon: "call_to_action", label: qsTr("Dock"), group: "see",
            words: qsTr("barre applications boutons rapides barre des tâches batterie")},
        {id: "panneaux", icon: "dashboard", label: qsTr("Panneaux"), group: "see",
            words: qsTr("tableau de bord favoris réseaux bords navigateur")},
        {id: "ia", icon: "smart_toy", label: qsTr("IA"), group: "see",
            words: qsTr("compagnons robots pixels mascotte Claude Codex")},
        {id: "bureau", icon: "wallpaper", label: qsTr("Bureau et Winjets"), group: "see",
            words: qsTr("fond d’écran logo repère horloge météo zip")},
        {id: "fenetres", icon: "window", label: qsTr("Fenêtres"), group: "see",
            words: qsTr("rangement contour plein écran aperçus")},
        {id: "raccourcis", icon: "keyboard", label: qsTr("Raccourcis"), group: "do", words: qsTr("clavier touche Windows")},
        {id: "son", icon: "volume_up", label: qsTr("Son et médias"), group: "do",
            words: qsTr("volume musique paroles dictée reconnaissance Shazam")},
        {id: "notifications", icon: "notifications", label: qsTr("Notifications"), group: "do",
            words: qsTr("ne pas déranger son messages")},
        {id: "telephone", icon: "smartphone", label: qsTr("Téléphone"), group: "do", words: qsTr("LocalSend fichiers Wi-Fi")},
        {id: "verrouillage", icon: "lock", label: qsTr("Verrouillage"), group: "do", words: qsTr("mot de passe absence")},
        {id: "systeme", icon: "settings", label: qsTr("Système"), group: "do",
            words: qsTr("langue démarrage mise à jour fichiers presse-papiers température météo ville")}
    ]

    function fold(s: var): string {
        return String(s ?? "").normalize("NFD").replace(/[\u0300-\u036f]/g, "").replace(/[’‘]/g, "'").toLowerCase();
    }

    function focusSearch(): void {
        field.forceActiveFocus();
    }

    function activate(item: var): void {
        if (!item.hit) {
            chosen(item.id);
            return;
        }
        const id = item.id;
        field.text = "";
        resultChosen(id);
    }

    // Réglages de l’index, plus les lignes qui n’existent qu’à l’exécution (une par raccourci, une par réseau).
    function allSettings(): var {
        const companions = typeof Compagnons !== "undefined" && !!Compagnons;
        const out = SettingsIndex.entries.filter(e => companions || !e.id.startsWith("compagnons"));
        for (const sc of (Bridge.settings.shortcuts ?? []))
            out.push({
                id: "sc:" + sc.id,
                page: "raccourcis",
                section: qsTr(sc.group ?? ""),
                label: qsTr(sc.label ?? ""),
                desc: sc.combo ?? "",
                kw: "raccourci shortcut clavier keyboard touche " + (sc.id ?? "")
            });
        for (const net of (Bridge.social?.networks ?? []))
            out.push({
                id: "net:" + net.id,
                page: "panneaux",
                section: qsTr("Réseaux sociaux"),
                label: net.name ?? net.id,
                desc: "",
                kw: "reseau social network compte"
            });
        return out;
    }

    // Tous les mots doivent correspondre ; le libellé compte d’abord, sinon l’ordre de l’index.
    function search(q: string): var {
        const words = q.split(/\s+/);
        const first = [], then = [];
        for (const e of allSettings()) {
            const page = entries.find(p => p.id === e.page);
            const head = fold(e.label);
            const hay = [head, fold(e.desc), fold(e.section), fold(page.label), fold(e.kw)].join(" ");
            if (!words.every(w => hay.includes(w)))
                continue;
            (words.every(w => head.includes(w)) ? first : then).push({
                id: e.id,
                icon: page.icon,
                label: e.label,
                where: page.label,
                group: "",
                hit: true
            });
        }
        return first.concat(then);
    }

    readonly property var shown: {
        const q = fold(query.trim());
        return q === "" ? entries : entries.filter(e => fold(e.label + " " + e.words).includes(q)).concat(search(q));
    }

    Rectangle {
        anchors.right: parent.right
        width: 1
        height: parent.height
        color: Qt.alpha(Colours.palette.m3onSurface, 0.14)
    }

    ColumnLayout {
        anchors.fill: parent
        anchors.topMargin: Appearance.px(26)
        anchors.leftMargin: Appearance.px(16)
        anchors.rightMargin: Appearance.px(16)
        anchors.bottomMargin: Appearance.px(12)
        spacing: Appearance.px(12)

        Rectangle {
            Layout.fillWidth: true
            implicitHeight: Appearance.px(44)
            radius: height / 2
            color: Qt.alpha(Colours.palette.m3shadow, 0.22)
            border.width: field.activeFocus ? 2 : 0
            border.color: Colours.palette.m3primary

            I {
                id: glass

                anchors.left: parent.left
                anchors.leftMargin: Appearance.px(16)
                anchors.verticalCenter: parent.verticalCenter
                text: "search"
            }
            TextInput {
                id: field

                objectName: "navSearch"
                anchors.left: glass.right
                anchors.right: parent.right
                anchors.leftMargin: Appearance.px(12)
                anchors.rightMargin: Appearance.px(14)
                anchors.verticalCenter: parent.verticalCenter
                clip: true
                activeFocusOnTab: true
                font.family: Appearance.font.family.sans
                font.pointSize: Appearance.px(15) * 0.75
                color: Colours.palette.m3onSurface
                cursorDelegate: Rectangle {
                    width: 1
                    visible: field.cursorVisible
                    color: Colours.palette.m3primary
                }
                Accessible.name: qsTr("Rechercher")
                onAccepted: if (nav.shown.length > 0)
                    nav.activate(nav.shown[0])
                Keys.onEscapePressed: event => {
                    event.accepted = text !== "";
                    text = "";
                }

                T {
                    anchors.fill: parent
                    visible: field.text === ""
                    text: qsTr("Rechercher")
                    size: 15
                    secondary: true
                }
            }
        }

        Flickable {
            id: scroll

            Layout.fillWidth: true
            Layout.fillHeight: true
            contentWidth: width
            contentHeight: list.implicitHeight
            boundsBehavior: Flickable.StopAtBounds
            clip: true

            Column {
                id: list

                width: scroll.width
                spacing: Appearance.px(3)

                Repeater {
                    model: nav.shown

                    Column {
                        id: entry

                        required property var modelData
                        required property int index
                        readonly property bool heading: modelData.group !== ""
                            && (index === 0 || nav.shown[index - 1].group !== modelData.group)
                        readonly property bool hit: modelData.hit === true
                        readonly property bool active: !hit && nav.current === modelData.id

                        width: list.width

                        T {
                            visible: entry.heading
                            width: parent.width
                            leftPadding: Appearance.px(15)
                            topPadding: Appearance.px(12)
                            bottomPadding: Appearance.px(6)
                            text: entry.modelData.group === "see" ? qsTr("Ce que tu vois") : qsTr("Ce que ça fait")
                            size: 12.5
                            secondary: true
                        }

                        Rectangle {
                            id: item

                            function activate(): void {
                                nav.activate(entry.modelData);
                            }

                            objectName: (entry.hit ? "navResult-" : "nav-") + entry.modelData.id
                            width: parent.width
                            height: Math.max(Appearance.px(44), texts.implicitHeight + Appearance.px(12))
                            radius: Appearance.px(22)
                            color: entry.active ? Colours.palette.m3primary : "transparent"
                            activeFocusOnTab: true
                            Keys.onPressed: event => KeyNav.activate(event, activate)
                            Accessible.role: Accessible.PageTab
                            Accessible.name: entry.modelData.label
                            Accessible.selected: entry.active
                            Accessible.onPressAction: activate()

                            StateLayer {
                                function onClicked(): void {
                                    item.activate();
                                }
                            }

                            RowLayout {
                                anchors.fill: parent
                                anchors.leftMargin: Appearance.px(15)
                                anchors.rightMargin: Appearance.px(10)
                                spacing: Appearance.px(13)

                                I {
                                    text: entry.modelData.icon
                                    size: 20
                                    color: entry.active ? Colours.palette.m3onPrimary : Colours.palette.m3primary
                                }
                                ColumnLayout {
                                    id: texts

                                    Layout.fillWidth: true
                                    spacing: 0

                                    T {
                                        text: entry.modelData.label
                                        size: entry.hit ? 14 : 15.5
                                        bold: entry.active
                                        color: entry.active ? Colours.palette.m3onPrimary : Colours.palette.m3onSurface
                                    }
                                    T {
                                        visible: entry.hit
                                        text: entry.modelData.where ?? ""
                                        size: 12
                                        secondary: true
                                    }
                                }
                            }

                            FocusRing {
                                target: item
                                visible: item.activeFocus
                            }
                        }
                    }
                }
            }
        }
    }
}
