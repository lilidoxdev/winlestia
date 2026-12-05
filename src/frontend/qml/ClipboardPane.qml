import QtQuick
import QtQuick.Layouts
import QtQuick.Controls as C
import qs.components
import qs.components.controls
import qs.components.containers
import qs.services
import qs.config

Item {
    implicitHeight: Math.min(Appearance.px(640), Bridge.screenHeight - Appearance.px(90))
    ColumnLayout {
        id: root
        spacing: Appearance.spacing.large
        anchors.fill: parent

        RowLayout {
            Layout.fillWidth: true
            spacing: Appearance.spacing.normal
            MaterialIcon {
                text: "content_paste"
                font.pointSize: Appearance.font.size.extraLarge
                color: Colours.palette.m3primary
            }
            Column {
                StyledText {
                    text: qsTr("Presse-papiers")
                    font.pointSize: Appearance.font.size.title
                }
                StyledText {
                    text: qsTr("Clique sur un élément pour le recopier")
                    font.pointSize: Appearance.font.size.small
                    color: Colours.palette.m3outline
                }
            }
            Item {
                Layout.fillWidth: true
            }
            IconButton {
                icon: "close"
                type: IconButton.Text
                onClicked: Bridge.closePanel()
            }
        }
        StyledRect {
            Layout.fillWidth: true
            implicitHeight: Appearance.px(48)
            radius: Appearance.rounding.large
            color: Colours.palette.m3surfaceContainer
            StyledTextField {
                id: query
                anchors.fill: parent
                anchors.leftMargin: Appearance.px(18)
                anchors.rightMargin: Appearance.px(18)
                placeholderText: qsTr("Rechercher dans l’historique")
            }
        }
        StyledListView {
            id: list
            Layout.fillWidth: true
            Layout.fillHeight: true
            clip: true
            spacing: Appearance.spacing.small
            reuseItems: true
            model: root.visible ? Bridge.clipboardItems.filter(e => e.text.toLocaleLowerCase().includes(query.text.toLocaleLowerCase()))
                : []
            delegate: StyledRect {
                id: row
                required property var modelData
                width: list.width
                implicitHeight: Appearance.px(76)
                radius: Appearance.rounding.normal
                color: Colours.palette.m3surfaceContainerLow
                StateLayer {
                    function onClicked() {
                        Bridge.action("clipboardCopy", {
                            id: row.modelData.id
                        });
                        Bridge.closePanel();
                    }
                }
                RowLayout {
                    anchors.fill: parent
                    anchors.margins: Appearance.padding.large
                    spacing: Appearance.spacing.larger
                    MaterialIcon {
                        text: row.modelData.kind === "image" ? "image" : "notes"
                        font.pointSize: Appearance.font.size.title
                        color: Colours.palette.m3primary
                    }
                    Image {
                        Layout.preferredWidth: Appearance.px(55)
                        Layout.preferredHeight: Appearance.px(45)
                        sourceSize.width: Math.ceil(55 * Screen.devicePixelRatio)
                        sourceSize.height: Math.ceil(45 * Screen.devicePixelRatio)
                        source: Bridge.localUrl(row.modelData.image)
                        visible: row.modelData.kind === "image"
                        asynchronous: true
                        fillMode: Image.PreserveAspectFit
                    }
                    Column {
                        Layout.fillWidth: true
                        StyledText {
                            width: parent.width
                            text: row.modelData.text || qsTr("Image copiée")
                            maximumLineCount: 2
                            wrapMode: Text.Wrap
                            elide: Text.ElideRight
                            font.pointSize: Appearance.font.size.normal
                        }
                        StyledText {
                            text: row.modelData.at
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3outline
                        }
                    }
                    IconButton {
                        icon: "keep"
                        toggle: true
                        checked: row.modelData.pinned
                        type: IconButton.Text
                        onClicked: Bridge.action("clipboardPin", {
                            id: row.modelData.id
                        })
                    }
                }
            }
            C.ScrollBar.vertical: StyledScrollBar {
                flickable: list
            }
            EmptyState {
                anchors.centerIn: parent
                visible: list.count === 0
                icon: "content_paste_off"
                title: Bridge.settings.clipboardHistory ? qsTr("Aucun élément dans cet historique")
                    : qsTr("L’historique est désactivé")
                body: Bridge.settings.clipboardHistory ? "" : qsTr("Active-le dans les paramètres pour retrouver ce que tu copies.")
            }
        }
        RowLayout {
            Layout.fillWidth: true
            StyledText {
                text: qsTr("Historique local · aucun envoi en ligne")
                font.pointSize: Appearance.font.size.small
                color: Colours.palette.m3outline
                Layout.fillWidth: true
            }
            IconTextButton {
                text: qsTr("Paramètres")
                icon: "settings"
                type: IconTextButton.Text
                onClicked: Bridge.navigate("settings")
            }
        }
    }
}
