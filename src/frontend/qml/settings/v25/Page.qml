import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "Defaults.js" as Defaults

// Gabarit d'une page : en-tête (titre, sous-titre, « Remettre par défaut », fermer), contenu défilant, confirmation.
FocusScope {
    id: page

    property string pageId
    property string title
    property string subtitle
    property var host
    property bool resettable: true
    property bool confirming: false
    // Texte de confirmation propre à la page ; vide = texte commun.
    property string resetText
    default property alias content: body.data
    property alias flick: scroll
    property var wanted: null

    function pref(key: string, value: var): void {
        const args = typeof value === "boolean" ? {
            key: key,
            enabled: value
        } : {
            key: key,
            value: value
        };
        Bridge.action("preference", args);
    }

    // Amène en haut une section que l’on vient d’ouvrir ; la hauteur du contenu n’est connue qu’après sa mise en page.
    function bringUp(item: var): void {
        wanted = item;
        glideTo(item.mapToItem(scroll.contentItem, 0, 0).y - Appearance.px(24));
    }

    function glideTo(y: real): void {
        glide.stop();
        glide.to = Math.max(0, Math.min(y, scroll.contentHeight - scroll.height));
        glide.start();
    }

    function reset(): void {
        confirming = false;
        for (const step of Defaults.actions(pageId, Bridge.settings.shortcuts ?? []))
            Bridge.action(step.action, step.args);
    }

    Flickable {
        id: scroll

        objectName: "v25Scroll"
        anchors.fill: parent
        contentWidth: width
        contentHeight: column.implicitHeight + Appearance.px(58)
        boundsBehavior: Flickable.StopAtBounds
        clip: true
        enabled: !page.confirming
        onContentHeightChanged: if (page.wanted)
            page.bringUp(page.wanted)
        onDragStarted: {
            page.wanted = null;
            glide.stop();
        }

        NumberAnimation {
            id: glide

            target: scroll
            property: "contentY"
            duration: Appearance.anim.durations.small
            easing.type: Easing.BezierSpline
            easing.bezierCurve: Appearance.anim.curves.expressiveEffects
            onFinished: page.wanted = null
        }

        // La molette ne passe pas par l’élan de Flickable : il avalerait le premier clic après un défilement.
        WheelHandler {
            acceptedDevices: PointerDevice.Mouse | PointerDevice.TouchPad
            onWheel: event => {
                page.wanted = null;
                if (event.pixelDelta.y !== 0) {
                    glide.stop();
                    scroll.contentY = Math.max(0, Math.min(scroll.contentY - event.pixelDelta.y, scroll.contentHeight - scroll.height));
                } else if (event.angleDelta.y !== 0) {
                    page.glideTo((glide.running ? glide.to : scroll.contentY) - event.angleDelta.y / 120 * Appearance.px(90));
                }
            }
        }

        ColumnLayout {
            id: column

            x: Appearance.px(34)
            y: Appearance.px(30)
            width: scroll.width - Appearance.px(68)
            spacing: Appearance.px(18)

            GridLayout {
                Layout.fillWidth: true
                columns: heading.implicitWidth + buttons.implicitWidth + columnSpacing <= column.width ? 2 : 1
                columnSpacing: Appearance.px(12)
                rowSpacing: Appearance.px(4)

                T {
                    id: heading

                    Layout.minimumWidth: 0
                    text: page.title
                    size: 30
                    bold: true
                }
                RowLayout {
                    id: buttons

                    Layout.alignment: Qt.AlignRight | Qt.AlignTop
                    spacing: Appearance.px(8)

                    Btn {
                        objectName: "resetButton"
                        visible: page.resettable
                        icon: "undo"
                        text: qsTr("Remettre par défaut")
                        onClicked: {
                            page.confirming = true;
                            cancel.forceActiveFocus();
                        }
                    }
                    Btn {
                        objectName: "closeButton"
                        icon: "close"
                        color: "transparent"
                        Accessible.name: qsTr("Fermer")
                        onClicked: page.host?.close()
                    }
                }
                T {
                    Layout.columnSpan: parent.columns
                    text: page.subtitle
                    size: 15
                    secondary: true
                }
            }

            ColumnLayout {
                id: body

                Layout.fillWidth: true
                spacing: Appearance.px(18)
            }
        }
    }

    Rectangle {
        anchors.fill: parent
        visible: page.confirming
        color: Qt.alpha(Colours.surfaceBase, 0.7)
        Keys.onEscapePressed: page.confirming = false

        MouseArea {
            anchors.fill: parent
            onWheel: {}
        }

        Rectangle {
            anchors.centerIn: parent
            width: Math.min(parent.width - Appearance.px(40), Appearance.px(440))
            height: dialog.implicitHeight + Appearance.px(40)
            radius: Appearance.px(22)
            color: Colours.surfaceBase
            border.width: 1
            border.color: Colours.palette.m3outlineVariant
            Accessible.role: Accessible.Dialog
            Accessible.name: qsTr("Remettre par défaut ?")

            ColumnLayout {
                id: dialog

                anchors.centerIn: parent
                width: parent.width - Appearance.px(40)
                spacing: Appearance.px(12)

                T {
                    text: qsTr("Remettre par défaut ?")
                    size: 18
                    bold: true
                }
                T {
                    text: page.resetText ||
                        qsTr("Les réglages de « %1 » reviennent à leur valeur d’origine. Tes mots de passe, comptes, appareils, "
                            + "favoris et Winjets restent.").arg(page.title)
                    secondary: true
                }
                Buttons {
                    Btn {
                        id: cancel

                        objectName: "resetCancel"
                        text: qsTr("Annuler")
                        onClicked: page.confirming = false
                    }
                    Btn {
                        objectName: "resetConfirm"
                        primary: true
                        text: qsTr("Remettre par défaut")
                        onClicked: page.reset()
                    }
                }
            }
        }
    }
}
