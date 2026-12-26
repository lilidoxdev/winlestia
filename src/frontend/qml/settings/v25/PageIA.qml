import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import ".."
import "../../CompagnonsPlace.js" as Place
import "Defaults.js" as Defaults

// Compagnons IA : leur place sur le dock, les personnages et les robots, les applications suivies.
Page {
    id: page

    // Absent si la liaison n'est pas fournie (aperçus, tests). Ses réglages sont dans compagnons.json.
    readonly property var link: typeof Compagnons === "undefined" ? null : Compagnons
    readonly property var apps: Array.from(link?.installed ?? [])
    readonly property var followed: Array.from(link?.activeKeys ?? [])
    readonly property var pals: apps.filter(a => followed.includes(a.key))
    readonly property bool on: link?.enabled ?? false
    readonly property bool pixels: link?.pixels ?? true
    readonly property bool robots: link?.robots ?? true
    readonly property real place: link?.position ?? -1
    // Les trois qui illustrent les cartes : ceux que l'on suit d'abord.
    readonly property var models: pals.map(a => a.key).concat(["claude", "codex", "opencode"])
        .filter((k, i, all) => all.indexOf(k) === i).slice(0, 3)

    function about(key: string): string {
        if (key === "codex" || key === "claude")
            return qsTr("Activité, questions et quota");
        if (key === "opencode")
            return qsTr("Activité et usage");
        if (key === "antigravity")
            return qsTr("Activité et questions");
        if (key === "cursor")
            return qsTr("Activité");
        return qsTr("Ouvert ou fermé");
    }

    function reset(): void {
        confirming = false;
        for (const setter in Defaults.COMPAGNONS)
            link[setter](Defaults.COMPAGNONS[setter]);
    }

    pageId: "ia"
    resettable: !!link
    title: qsTr("IA")
    subtitle: qsTr("Tes compagnons : ce que font tes applications IA, d’un coup d’œil.")
    resetText:
        qsTr("Les personnages et les robots sont rallumés et leur place redevient automatique. Les applications suivies ne changent pas.")

    // Une image d'une planche de personnage : 12 poses de 36 points de large.
    component Pixel: Image {
        property string app
        property int frame: 0
        property int row: 0
        property int rows: 36
        property real cell: 1

        width: 36 * cell
        height: rows * cell
        source: app === "" ? "" : Qt.resolvedUrl("../../../assets/compagnons/" + app + ".png")
        // La planche est dessinée à 8 pixels par point.
        sourceClipRect: Qt.rect(288 * frame, 8 * row, 288, 8 * rows)
        smooth: false
    }

    Card {
        visible: !page.link

        T {
            text: qsTr("Les compagnons ne sont pas disponibles ici.")
            secondary: true
        }
    }

    ColumnLayout {
        objectName: "compagnonsPosition"
        visible: !!page.link
        Layout.fillWidth: true
        spacing: Appearance.px(10)

        Desk {
            id: desk

            // Le dock du mini-écran et la place des personnages dessus. `k` : un point du mini-dock (10 cases de 30, écart 6).
            readonly property real k: u * dockZoom
            readonly property real dockWidth: 404 * k
            readonly property real dockLeft: (width - dockWidth) / 2
            readonly property real fine: k
            readonly property real span: 39 * fine * page.pals.length
            readonly property real margin: 10 * k
            // Automatique : au-dessus de la corbeille, des fichiers et de la recherche, comme sur le vrai dock.
            readonly property real autoMiddle: Math.max(margin + span / 2, 94 * k)
            readonly property real middle: page.place < 0 ? autoMiddle : Place.centre(page.place, dockWidth, span, margin)

            function drag(to: real): void {
                page.link.previewPosition(Place.position(to - dockLeft, dockWidth, span, margin));
            }

            function step(by: real): void {
                const from = page.place < 0 ? Place.position(autoMiddle, dockWidth, span, margin) : page.place;
                page.link.setPosition(Math.max(0, Math.min(1, from + by)));
            }

            objectName: "iaDesk"
            app: false
            dockZoom: 1.25
            Layout.fillWidth: true
            Layout.preferredHeight: Appearance.px(230)
            radius: Appearance.px(24)

            Item {
                id: group

                objectName: "iaPals"
                visible: page.pals.length > 0
                enabled: page.on && page.pixels
                opacity: enabled ? 1 : 0.35
                x: desk.dockLeft + desk.middle - width / 2
                y: desk.dockTop - height
                width: desk.span
                height: 27 * desk.fine
                activeFocusOnTab: true
                Accessible.role: Accessible.Slider
                Accessible.name: qsTr("Place des personnages")
                Accessible.description: qsTr("Flèches gauche et droite pour les déplacer")
                Keys.onLeftPressed: desk.step(-0.05)
                Keys.onRightPressed: desk.step(0.05)

                Repeater {
                    model: page.pals

                    // Comme sur le vrai dock : la tête dépasse et les mains tiennent le bord.
                    Item {
                        id: pal

                        required property var modelData
                        required property int index

                        x: 39 * desk.fine * index + 1.5 * desk.fine
                        width: 36 * desk.fine
                        height: group.height
                        clip: true

                        Pixel {
                            app: pal.modelData.key
                            cell: desk.fine
                            row: 36
                            y: 7 * desk.fine
                        }
                        Pixel {
                            app: pal.modelData.key
                            cell: desk.fine
                            row: 72
                            rows: 16
                            y: 10 * desk.fine
                        }
                    }
                }

                MouseArea {
                    id: grab

                    property real offset: 0
                    property real start: 0
                    property bool moved: false

                    function release(): void {
                        if (moved)
                            page.link.setPosition(page.link.position);
                        moved = false;
                    }

                    anchors.fill: parent
                    preventStealing: true
                    cursorShape: pressed ? Qt.ClosedHandCursor : Qt.OpenHandCursor
                    onPressed: mouse => {
                        group.forceActiveFocus();
                        start = mapToItem(desk, mouse.x, 0).x;
                        offset = start - desk.dockLeft - desk.middle;
                    }
                    onPositionChanged: mouse => {
                        const x = mapToItem(desk, mouse.x, 0).x;
                        if (!moved && Math.abs(x - start) < Appearance.px(8))
                            return;
                        moved = true;
                        desk.drag(x - offset);
                    }
                    onReleased: release()
                    onCanceled: release()
                    Component.onDestruction: release()
                }

                Rectangle {
                    anchors.fill: parent
                    anchors.margins: -Appearance.px(3)
                    visible: group.activeFocus
                    color: "transparent"
                    radius: Appearance.px(8)
                    border.width: 2
                    border.color: Colours.palette.m3primary
                }
            }
        }

        T {
            objectName: "iaPositionHint"
            horizontalAlignment: Text.AlignHCenter
            text: !page.on ? qsTr("Les compagnons sont coupés : allume-les pour choisir leur place.")
                : !page.pixels ? qsTr("Les personnages du dock sont coupés : allume-les pour choisir leur place.")
                : page.pals.length === 0 ? qsTr("Suis une application pour voir son personnage ici.")
                : qsTr("Glisse-les pour choisir leur place")
            secondary: true
        }
        Segments {
            name: "iaPlace"
            enabled: page.on && page.pixels
            opacity: enabled ? 1 : 0.5
            model: [
                {label: qsTr("Automatique"), value: -1},
                {label: qsTr("À gauche"), value: 0},
                {label: qsTr("Au centre"), value: 0.5},
                {label: qsTr("À droite"), value: 1}
            ]
            current: page.place
            onChosen: v => page.link.setPosition(v)
        }
    }

    Card {
        visible: !!page.link

        SwitchRow {
            objectName: "compagnonsToggle"
            title: qsTr("Compagnons IA")
            hint: qsTr("Ils te montrent ce que font tes applications IA sans que tu aies à les ouvrir.")
            value: page.on
            onToggled: v => page.link.setEnabled(v)
        }
    }

    Columns {
        visible: !!page.link
        count: 2
        min: 300

        Repeater {
            model: [
                {id: "compagnonsPixels", pixel: true, title: qsTr("Personnages du dock"),
                    hint:
                        qsTr("Des petits personnages en pixels au-dessus du dock. Ils montrent qui travaille, "
                            + "qui t’attend, et ton quota au survol.")},
                {id: "compagnonsRobots", pixel: false, title: qsTr("Robots 3D du bureau"),
                    hint: qsTr("Ils se promènent sur le bureau, s’installent sur tes widgets et viennent te prévenir au bord de l’écran.")}
            ]

            Card {
                id: kind

                required property var modelData
                readonly property bool lit: modelData.pixel ? page.pixels : page.robots

                opacity: page.on ? 1 : 0.5

                Row {
                    Layout.alignment: Qt.AlignHCenter
                    Layout.preferredHeight: Appearance.px(104)
                    spacing: Appearance.px(12)
                    opacity: kind.lit ? 1 : 0.3

                    Repeater {
                        model: page.models

                        Item {
                            id: figure

                            required property string modelData

                            width: Appearance.px(86)
                            height: Appearance.px(104)

                            Pixel {
                                visible: kind.modelData.pixel
                                anchors.centerIn: parent
                                app: kind.modelData.pixel ? figure.modelData : ""
                                cell: Appearance.px(86) / 36
                            }
                            Image {
                                visible: !kind.modelData.pixel
                                anchors.fill: parent
                                source: kind.modelData.pixel ? ""
                                    : Qt.resolvedUrl("../../../compagnons/planches/" + figure.modelData + "/coucou.webp")
                                sourceClipRect: Qt.rect(0, 0, 168, 204)
                                fillMode: Image.PreserveAspectFit
                                asynchronous: true
                                mipmap: true
                            }
                        }
                    }
                }
                T {
                    objectName: kind.modelData.id + "Off"
                    visible: !kind.lit
                    horizontalAlignment: Text.AlignHCenter
                    text: qsTr("Coupés")
                    bold: true
                    color: Colours.palette.m3error
                }
                SwitchRow {
                    objectName: kind.modelData.id
                    title: kind.modelData.title
                    hint: kind.modelData.hint
                    value: kind.lit
                    usable: page.on
                    onToggled: v => kind.modelData.pixel ? page.link.setPixels(v) : page.link.setRobots(v)
                }
            }
        }
    }

    Card {
        objectName: "compagnonsChoix"
        visible: !!page.link

        Heading {
            title: qsTr("Applications suivies")
            hint: qsTr("Applications IA trouvées sur ce PC ; leur quota est lu en local quand elles le donnent")
        }
        T {
            objectName: "iaNoApp"
            visible: page.apps.length === 0
            text: qsTr("Aucune application IA trouvée sur ce PC")
            secondary: true
        }
        GridLayout {
            id: grid

            visible: page.apps.length > 0
            Layout.fillWidth: true
            columns: Math.max(1, Math.floor(width / Appearance.px(290)))
            columnSpacing: Appearance.px(10)
            rowSpacing: Appearance.px(10)
            uniformCellWidths: true

            Repeater {
                model: page.apps

                Rectangle {
                    id: tile

                    required property var modelData
                    readonly property bool followed: page.followed.includes(modelData.key)

                    function activate(): void {
                        if (page.on)
                            page.link.setActive(modelData.key, !followed);
                    }

                    objectName: "compagnon_" + modelData.key
                    Layout.fillWidth: true
                    Layout.fillHeight: true
                    implicitHeight: line.implicitHeight + Appearance.px(20)
                    radius: Appearance.px(16)
                    color: Qt.alpha(Colours.palette.m3onSurface, 0.06)
                    opacity: page.on ? 1 : 0.5

                    RowLayout {
                        id: line

                        anchors.left: parent.left
                        anchors.right: parent.right
                        anchors.verticalCenter: parent.verticalCenter
                        anchors.margins: Appearance.px(12)
                        spacing: Appearance.px(12)

                        Image {
                            Layout.preferredWidth: Appearance.px(48)
                            Layout.preferredHeight: Appearance.px(48)
                            source: Qt.resolvedUrl("../../../assets/marques/" + tile.modelData.key + ".svg")
                            sourceSize: Qt.size(Appearance.px(96), Appearance.px(96))
                        }
                        ColumnLayout {
                            Layout.fillWidth: true
                            spacing: Appearance.px(1)

                            T {
                                text: tile.modelData.name
                                size: 15.5
                                bold: true
                            }
                            T {
                                text: qsTr("Robot %1").arg(tile.modelData.robot ?? "")
                                size: 12.5
                                secondary: true
                            }
                            T {
                                text: page.about(tile.modelData.key)
                                size: 12.5
                                secondary: true
                            }
                        }
                        SettingsSwitch {
                            value: tile.followed
                            enabled: page.on
                            accessibleName: qsTr("Suivre %1").arg(tile.modelData.name)
                            focusRing.visible: true
                            onToggled: page.link.setActive(tile.modelData.key, checked)
                        }
                    }
                }
            }
        }
    }

    Card {
        visible: !!page.link

        Heading {
            title: qsTr("Ce qu’ils te disent")
        }
        Columns {
            count: 4
            min: 150
            gap: 10

            Repeater {
                // Les poses du dock : travail, question, terminé, sommeil.
                model: [
                    {frame: 2, title: qsTr("Travaille"), hint: qsTr("Ton application est en train de travailler.")},
                    {frame: 6, title: qsTr("T’attend"), hint: qsTr("Elle te pose une question ou demande ton accord.")},
                    {frame: 8, title: qsTr("A terminé"), hint: qsTr("Elle a fini, tu peux aller voir.")},
                    {frame: 10, title: qsTr("Dort"), hint: qsTr("Application fermée, ou quota épuisé.")}
                ]

                ColumnLayout {
                    id: state

                    required property var modelData

                    Layout.fillWidth: true
                    Layout.alignment: Qt.AlignTop
                    spacing: Appearance.px(4)

                    Pixel {
                        Layout.alignment: Qt.AlignHCenter
                        Layout.preferredWidth: width
                        Layout.preferredHeight: height
                        app: page.models[0]
                        frame: state.modelData.frame
                        cell: Appearance.px(72) / 36
                    }
                    T {
                        text: state.modelData.title
                        horizontalAlignment: Text.AlignHCenter
                        bold: true
                    }
                    T {
                        text: state.modelData.hint
                        horizontalAlignment: Text.AlignHCenter
                        size: 12.5
                        secondary: true
                    }
                }
            }
        }
        T {
            text: qsTr("Sur le dock : un clic le fait sortir, un second ouvre son application, le clic droit ouvre son menu. "
                + "Sur le bureau, attrape son robot pour le poser ailleurs.")
            size: 13
            secondary: true
        }
    }
}
