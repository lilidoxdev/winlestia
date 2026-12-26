import QtQuick
import qs.config
import qs.services

// Fiche d'une fonction, sans cadre : grand visuel aux proportions de l'écran à gauche, texte centré à droite.
Item {
    id: sheet

    property var feature: null
    property real k: 1
    // Hauteur / largeur de l'écran.
    property real ratio: 0.5625
    signal back
    signal step(int by)
    signal tried
    signal adjust(string section)

    function play(): void {
        picture.play();
        scroll.contentY = 0;
    }

    function px(v: real): int {
        return Math.round(v * k);
    }

    function fs(v: real): int {
        return Math.max(13, Math.round(v * k));
    }

    // « Ctrl+Alt+M » -> une touche par élément ; « Ctrl++ » garde son plus.
    function caps(combo: string): var {
        if (combo === "")
            return [qsTr("Aucun")];
        const parts = combo.split("+").filter(p => p !== "");
        return (combo.endsWith("+") ? parts.concat(["+"]) : parts).map(p => qsTr(p.trim()));
    }

    Item {
        id: bar

        width: parent.width
        height: previous.height

        DiscoverButton {
            objectName: "sheetBack"
            k: sheet.k
            icon: "arrow_back"
            text: qsTr("Retour")
            onClicked: sheet.back()
        }
        Row {
            anchors.right: parent.right
            spacing: sheet.px(8)

            DiscoverButton {
                id: previous

                objectName: "sheetPrevious"
                k: sheet.k
                icon: "chevron_left"
                Accessible.name: qsTr("Fonction précédente")
                onClicked: sheet.step(-1)
            }
            DiscoverButton {
                objectName: "sheetNext"
                k: sheet.k
                icon: "chevron_right"
                Accessible.name: qsTr("Fonction suivante")
                onClicked: sheet.step(1)
            }
        }
    }

    Item {
        id: body

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.top: bar.bottom
        anchors.topMargin: sheet.px(12)
        anchors.bottom: parent.bottom

        DiscoverVisual {
            id: picture

            objectName: "sheetVisual"
            width: Math.round(Math.min(body.width * 0.58, body.height / sheet.ratio))
            height: Math.round(width * sheet.ratio)
            anchors.verticalCenter: parent.verticalCenter
            radius: sheet.px(24)
            kind: sheet.feature?.id ?? ""
        }

        Flickable {
            id: scroll

            anchors.left: picture.right
            anchors.leftMargin: sheet.px(32)
            anchors.right: parent.right
            anchors.verticalCenter: parent.verticalCenter
            height: Math.min(parent.height, column.implicitHeight)
            contentWidth: width
            contentHeight: column.implicitHeight
            boundsBehavior: Flickable.StopAtBounds
            clip: true

            Column {
                id: column

                width: scroll.width
                spacing: sheet.px(12)

                DiscoverText {
                    objectName: "sheetName"
                    width: parent.width
                    text: sheet.feature?.name ?? ""
                    size: sheet.fs(38)
                    weight: Font.ExtraBold
                }
                DiscoverText {
                    width: parent.width
                    bottomPadding: sheet.px(4)
                    text: sheet.feature?.purpose ?? ""
                    size: sheet.fs(19)
                    color: Colours.palette.m3onSurfaceVariant
                }

                Repeater {
                    model: sheet.feature?.steps ?? []

                    Row {
                        id: line

                        required property var modelData

                        width: column.width
                        spacing: sheet.px(12)

                        Rectangle {
                            width: sheet.px(40)
                            height: width
                            radius: width * 0.3
                            color: Colours.palette.m3surfaceContainerHigh

                            DiscoverText {
                                anchors.centerIn: parent
                                icon: true
                                text: line.modelData.icon
                                size: sheet.px(22)
                                color: Colours.palette.m3primary
                            }
                        }
                        Flow {
                            id: how

                            anchors.verticalCenter: parent.verticalCenter
                            width: parent.width - sheet.px(52)
                            spacing: sheet.px(8)

                            Row {
                                objectName: "sheetKeys"
                                visible: line.modelData.keys !== undefined
                                spacing: sheet.px(5)

                                Repeater {
                                    model: line.modelData.keys === undefined ? [] : sheet.caps(line.modelData.keys)

                                    Rectangle {
                                        required property string modelData

                                        width: Math.max(height, cap.implicitWidth + sheet.px(20))
                                        height: sheet.px(34)
                                        radius: sheet.px(9)
                                        color: Colours.palette.m3surfaceContainerHighest

                                        DiscoverText {
                                            id: cap

                                            anchors.centerIn: parent
                                            text: parent.modelData
                                            size: sheet.fs(15)
                                            weight: Font.DemiBold
                                            wrapMode: Text.NoWrap
                                        }
                                    }
                                }
                            }
                            DiscoverText {
                                width: Math.min(implicitWidth, how.width)
                                height: Math.max(implicitHeight, line.modelData.keys === undefined ? 0 : sheet.px(34))
                                verticalAlignment: Text.AlignVCenter
                                text: line.modelData.text
                                size: sheet.fs(16.5)
                            }
                        }
                    }
                }

                DiscoverText {
                    width: parent.width
                    visible: text !== ""
                    text: sheet.feature?.note ?? ""
                    size: sheet.fs(15)
                    color: Colours.palette.m3primary
                }

                Flow {
                    width: parent.width
                    topPadding: sheet.px(6)
                    spacing: sheet.px(10)

                    DiscoverButton {
                        objectName: "sheetTry"
                        k: sheet.k
                        visible: sheet.feature?.tryIt !== undefined && sheet.feature?.tryIt !== null
                        primary: true
                        icon: "play_arrow"
                        text: qsTr("Essayer")
                        onClicked: {
                            sheet.feature.tryIt();
                            sheet.tried();
                        }
                    }
                    DiscoverButton {
                        objectName: "sheetSettings"
                        k: sheet.k
                        visible: (sheet.feature?.section ?? "") !== ""
                        primary: sheet.feature?.off === true
                        icon: "tune"
                        text: sheet.feature?.sectionLabel ?? qsTr("Régler")
                        onClicked: sheet.adjust(sheet.feature.section)
                    }
                }
            }
        }
    }
}
