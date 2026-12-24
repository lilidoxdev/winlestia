// Carte Winlestia Link (haut droit de l'écran) : demande d'envoi entrant, puis réception, fin, annulation ou erreur.
// Chargée par Main.qml seulement tant que `Bridge.link.incoming` existe, sans prendre le focus.
// Aucune animation au repos ; un seul minuteur à tir unique, démarré à l'arrivée dans l'état « terminé » et arrêté dès que la carte se
// ferme.
import QtQuick
import QtQuick.Layouts
import QtQuick.Window
import qs.components
import qs.components.controls
import qs.components.effects
import qs.services
import qs.config

Window {
    id: root
    objectName: "linkPairPrompt"
    title: "Winlestia · Link"
    transientParent: null
    color: "transparent"
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | Qt.WindowDoesNotAcceptFocus

    readonly property var incoming: Bridge.link.incoming
    // request | accepted | receiving | done | cancelled | failed | "" (carte fermée) : l'état vient tel quel du backend.
    readonly property string mode: incoming ? incoming.state : ""
    readonly property bool active: mode === "accepted" || mode === "receiving"
    readonly property bool stopped: mode === "failed" || mode === "cancelled"

    // « Accepter » ne répond qu'un court instant après l'apparition d'une nouvelle demande : un clic visant la précédente est ignoré.
    readonly property string requestId: mode === "request" ? (incoming?.requestId ?? "") : ""
    property bool armed: false
    onRequestIdChanged: arm()
    Component.onCompleted: arm()
    function arm() {
        armed = false;
        if (requestId !== "")
            armDelay.restart();
    }

    readonly property int fileCount: incoming?.fileCount ?? 0
    readonly property var fileList: incoming?.fileList ?? []
    readonly property var shownFiles: fileList.slice(0, 3)
    readonly property int extraFiles: Math.max(0, fileCount - shownFiles.length)

    readonly property var fileIcons: ({
            "image": "image",
            "pdf": "picture_as_pdf",
            "audio": "graphic_eq",
            "video": "movie",
            "archive": "folder_zip",
            "other": "description"
        })
    readonly property string deviceIcon: {
        const t = String(incoming?.deviceType ?? "phone");
        return t === "tablet" ? "tablet" : t === "computer" ? "computer" : "smartphone";
    }
    readonly property string errorText: {
        const e = incoming?.error ?? "";
        return e === "disk_full" ? qsTr("Espace disque insuffisant") : e === "checksum" ? qsTr("Fichier corrompu (somme de contrôle)")
            : qsTr("Le transfert a été interrompu");
    }
    readonly property string cardTitle: {
        if (active)
            return qsTr("Réception en cours");
        if (mode === "done")
            return qsTr("Reçu dans %1").arg(incoming?.folderName ?? "");
        if (mode === "failed")
            return errorText;
        if (mode === "cancelled")
            return qsTr("Envoi annulé");
        return incoming?.name ?? "";
    }
    readonly property string subtitle: mode === "request" ? countPhrase() : (incoming?.name ?? "")

    function countText(n) {
        return n === 1 ? qsTr("1 fichier") : qsTr("%1 fichiers").arg(n);
    }
    function countPhrase() {
        return fileCount === 1 ? qsTr("veut vous envoyer 1 fichier") : qsTr("veut vous envoyer %1 fichiers").arg(fileCount);
    }
    function sizeText(bytes) {
        const units = [qsTr("o"), qsTr("Ko"), qsTr("Mo"), qsTr("Go"), qsTr("To")];
        let v = Number(bytes) || 0;
        let i = 0;
        while (v >= 1024 && i < units.length - 1) {
            v /= 1024;
            i++;
        }
        const n = i === 0 ? v.toFixed(0) : v.toFixed(1);
        return n.replace(".", qsTr("Séparateur décimal")) + " " + units[i];
    }
    function speedText() {
        const s = incoming?.speed ?? 0;
        if (s <= 0)
            return "";
        const eta = incoming?.eta ?? -1;
        const rate = qsTr("%1/s").arg(sizeText(s));
        if (eta < 0)
            return rate;
        return rate + " · " + (eta < 60 ? qsTr("encore %1 s").arg(eta) : qsTr("encore %1 min").arg(Math.ceil(eta / 60)));
    }
    function reject() {
        Bridge.action("linkPairReject", {
            requestId: root.incoming?.requestId ?? ""
        });
    }
    function accept() {
        if (!root.armed)
            return;
        Bridge.action("linkPairAccept", {
            requestId: root.requestId
        });
    }
    function closeCard() {
        if (mode === "request")
            reject();
        else if (active)
            Bridge.action("linkTransferCancel", {});
        else
            Bridge.action("linkTransferDismiss", {});
    }
    // Un seul fichier : lui ; sinon le dossier de réception. Un exécutable n'est jamais lancé : on l'affiche dans le dossier.
    function openTarget() {
        const paths = incoming?.paths ?? [];
        const target = fileCount === 1 && paths.length === 1 ? paths[0] : (incoming?.folder ?? "");
        if (!Bridge.linkTools.openReceived(target))
            Bridge.linkTools.showReceived(target);
        Bridge.action("linkTransferDismiss", {});
    }
    function showTarget() {
        const paths = incoming?.paths ?? [];
        Bridge.linkTools.showReceived(fileCount === 1 && paths.length === 1 ? paths[0] : (incoming?.folder ?? ""));
        Bridge.action("linkTransferDismiss", {});
    }

    readonly property real margin: Appearance.padding.large
    width: Appearance.px(380) + margin * 2
    readonly property real wantedHeight: card.implicitHeight + margin * 2
    property real shownHeight: wantedHeight
    Behavior on shownHeight {
        Anim {}
    }
    height: Math.round(shownHeight)
    x: Bridge.screenX + Bridge.screenWidth - width - Appearance.padding.large
    y: Bridge.screenY + Appearance.padding.large
    // Mode silencieux : la demande attend la fin du jeu (le moteur suspend son délai), puis le bouton se réarme.
    visible: mode !== "" && !(mode === "request" && Bridge.quiet)
    onVisibleChanged: if (visible) arm()

    property real reveal: visible ? 1 : 0
    Behavior on reveal {
        enabled: !Appearance.reducedEffects
        Anim {
            duration: Appearance.anim.durations.small
            easing.bezierCurve: Appearance.anim.curves.emphasizedDecel
        }
    }

    Timer {
        id: armDelay
        interval: 500
        repeat: false
        onTriggered: root.armed = true
    }

    // Tir unique : seulement tant que la carte « terminé » est affichée.
    Timer {
        interval: 8000
        repeat: false
        running: root.visible && root.mode === "done"
        onTriggered: Bridge.action("linkTransferDismiss", {})
    }

    Item {
        id: frame
        anchors.fill: parent
        anchors.margins: root.margin
        opacity: root.reveal
        scale: Appearance.reducedEffects ? 1 : 0.94 + 0.06 * root.reveal

        StyledRect {
            id: card
            anchors.fill: parent
            implicitHeight: column.implicitHeight + Appearance.padding.large * 2
            radius: Appearance.rounding.large
            color: "transparent"
            clip: true

            // Même verre que les menus ; repli opaque de GlassSurface quand le verre est coupé.
            GlassSurface {
                objectName: "linkBackground"
                anchors.fill: parent
                radius: card.radius
                level: "menu"
            }

            ColumnLayout {
                id: column
                anchors.left: parent.left
                anchors.right: parent.right
                anchors.top: parent.top
                anchors.margins: Appearance.padding.large
                spacing: Appearance.spacing.normal

                // En-tête : application, « à l'instant », fermer.
                RowLayout {
                    Layout.fillWidth: true
                    spacing: Appearance.spacing.small

                    MaterialIcon {
                        text: "devices"
                        color: Colours.palette.m3onSurfaceVariant
                        font.pointSize: Appearance.font.size.normal
                    }

                    StyledText {
                        Layout.fillWidth: true
                        text: "Winlestia Link"
                        font.pointSize: Appearance.font.size.small
                        color: Colours.palette.m3onSurfaceVariant
                    }

                    StyledText {
                        text: qsTr("à l’instant")
                        font.pointSize: Appearance.font.size.small
                        color: Colours.palette.m3onSurfaceVariant
                    }

                    IconButton {
                        objectName: "linkCardClose"
                        type: IconButton.Text
                        icon: "close"
                        onClicked: root.closeCard()
                    }
                }

                // Appareil : pastille ronde, titre, sous-titre.
                RowLayout {
                    Layout.fillWidth: true
                    spacing: Appearance.spacing.normal

                    StyledRect {
                        implicitWidth: Appearance.px(40)
                        implicitHeight: implicitWidth
                        radius: implicitWidth / 2
                        color: root.stopped ? Colours.palette.m3surfaceContainerHigh : Colours.palette.m3primaryContainer

                        MaterialIcon {
                            anchors.centerIn: parent
                            text: root.mode === "done" ? "check" : root.mode === "failed" ? "error" : root.mode === "cancelled" ? "block"
                                : root.deviceIcon
                            color: root.stopped ? Colours.palette.m3error : Colours.palette.m3onPrimaryContainer
                            font.pointSize: Appearance.font.size.larger
                        }
                    }

                    ColumnLayout {
                        Layout.fillWidth: true
                        spacing: 0

                        StyledText {
                            objectName: "linkCardTitle"
                            Layout.fillWidth: true
                            text: root.cardTitle
                            color: Colours.palette.m3onSurface
                            font.pointSize: Appearance.font.size.large
                            font.weight: Font.Medium
                            elide: Text.ElideRight
                        }

                        StyledText {
                            Layout.fillWidth: true
                            visible: text.length > 0
                            text: root.subtitle
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                            elide: Text.ElideRight
                        }
                    }
                }

                // ---- Envoi en attente : fichiers ----
                StyledRect {
                    objectName: "linkFilesPanel"
                    visible: root.mode === "request" && root.shownFiles.length > 0
                    Layout.fillWidth: true
                    implicitHeight: filesColumn.implicitHeight + Appearance.padding.normal * 2
                    radius: Appearance.rounding.normal
                    color: Colours.palette.m3surfaceContainerHigh

                    ColumnLayout {
                        id: filesColumn
                        anchors.left: parent.left
                        anchors.right: parent.right
                        anchors.top: parent.top
                        anchors.margins: Appearance.padding.normal
                        spacing: Appearance.spacing.small

                        Repeater {
                            model: root.shownFiles

                            RowLayout {
                                id: fileRow
                                required property var modelData
                                Layout.fillWidth: true
                                spacing: Appearance.spacing.small

                                StyledRect {
                                    implicitWidth: Appearance.px(32)
                                    implicitHeight: implicitWidth
                                    radius: Appearance.rounding.smaller
                                    color: Colours.palette.m3secondaryContainer

                                    MaterialIcon {
                                        anchors.centerIn: parent
                                        text: root.fileIcons[fileRow.modelData.fileType] ?? "description"
                                        color: Colours.palette.m3onSecondaryContainer
                                        font.pointSize: Appearance.font.size.larger
                                    }
                                }

                                StyledText {
                                    Layout.fillWidth: true
                                    text: fileRow.modelData.name
                                    color: Colours.palette.m3onSurface
                                    elide: Text.ElideMiddle
                                }

                                StyledText {
                                    text: root.sizeText(fileRow.modelData.size)
                                    font.pointSize: Appearance.font.size.small
                                    color: Colours.palette.m3onSurfaceVariant
                                }
                            }
                        }

                        RowLayout {
                            Layout.fillWidth: true
                            spacing: Appearance.spacing.small

                            StyledText {
                                Layout.fillWidth: true
                                text: root.extraFiles === 1 ? qsTr("+1 autre") : root.extraFiles > 1
                                    ? qsTr("+%1 autres").arg(root.extraFiles) : ""
                                font.pointSize: Appearance.font.size.small
                                color: Colours.palette.m3primary
                            }

                            StyledText {
                                text: qsTr("%1 · %2").arg(root.countText(root.fileCount)).arg(root.sizeText(root.incoming?.total ?? 0))
                                font.pointSize: Appearance.font.size.small
                                color: Colours.palette.m3onSurfaceVariant
                            }
                        }
                    }
                }

                RowLayout {
                    visible: root.mode === "request"
                    Layout.fillWidth: true
                    spacing: Appearance.spacing.small

                    TextButton {
                        objectName: "linkPairReject"
                        Layout.fillWidth: true
                        Layout.preferredWidth: 1
                        type: TextButton.Tonal
                        text: qsTr("Refuser")
                        verticalPadding: Appearance.padding.normal
                        onClicked: root.reject()
                    }

                    TextButton {
                        objectName: "linkPairAccept"
                        enabled: root.armed
                        opacity: root.armed ? 1 : 0.5
                        Layout.fillWidth: true
                        Layout.preferredWidth: 1
                        type: TextButton.Filled
                        text: qsTr("Accepter")
                        verticalPadding: Appearance.padding.normal
                        onClicked: root.accept()
                    }
                }

                // ---- Réception en cours ----
                ColumnLayout {
                    objectName: "linkReceiving"
                    visible: root.active
                    Layout.fillWidth: true
                    spacing: Appearance.spacing.small

                    StyledRect {
                        Layout.fillWidth: true
                        implicitHeight: Appearance.px(6)
                        radius: Appearance.rounding.full
                        color: Qt.alpha(Colours.palette.m3onSurface, 0.18)

                        StyledRect {
                            objectName: "linkProgressFill"
                            anchors.left: parent.left
                            anchors.top: parent.top
                            anchors.bottom: parent.bottom
                            width: parent.width * (root.incoming?.progress ?? 0)
                            radius: Appearance.rounding.full
                            color: Colours.palette.m3primary

                            Behavior on width {
                                Anim {
                                    duration: Appearance.anim.durations.small
                                }
                            }
                        }
                    }

                    RowLayout {
                        Layout.fillWidth: true

                        StyledText {
                            text: qsTr("%1 %").arg(root.incoming?.percent ?? 0)
                            font.weight: Font.Medium
                            color: Colours.palette.m3onSurface
                        }

                        StyledText {
                            Layout.fillWidth: true
                            horizontalAlignment: Text.AlignRight
                            text: root.speedText()
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                            elide: Text.ElideRight
                        }
                    }

                    RowLayout {
                        Layout.fillWidth: true
                        spacing: Appearance.spacing.small

                        StyledText {
                            Layout.fillWidth: true
                            text: root.incoming?.fileName ?? ""
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                            elide: Text.ElideMiddle
                        }

                        StyledText {
                            visible: (root.incoming?.fileIndex ?? 0) > 0
                            text: qsTr("fichier %1 sur %2").arg(root.incoming?.fileIndex ?? 0).arg(root.incoming?.fileCount ?? 0)
                            font.pointSize: Appearance.font.size.small
                            color: Colours.palette.m3onSurfaceVariant
                        }
                    }

                    TextButton {
                        objectName: "linkTransferCancel"
                        Layout.fillWidth: true
                        type: TextButton.Tonal
                        text: qsTr("Annuler")
                        verticalPadding: Appearance.padding.normal
                        onClicked: Bridge.action("linkTransferCancel", {})
                    }
                }

                // ---- Terminé ----
                RowLayout {
                    objectName: "linkDone"
                    visible: root.mode === "done"
                    Layout.fillWidth: true
                    spacing: Appearance.spacing.small

                    TextButton {
                        objectName: "linkShowInFolder"
                        Layout.fillWidth: true
                        Layout.preferredWidth: 1
                        type: TextButton.Tonal
                        text: qsTr("Afficher dans le dossier")
                        verticalPadding: Appearance.padding.normal
                        onClicked: root.showTarget()
                    }

                    TextButton {
                        objectName: "linkOpenReceived"
                        Layout.fillWidth: true
                        Layout.preferredWidth: 1
                        type: TextButton.Filled
                        text: qsTr("Ouvrir")
                        verticalPadding: Appearance.padding.normal
                        onClicked: root.openTarget()
                    }
                }

                // ---- Erreur ou annulation ----
                TextButton {
                    objectName: "linkErrorClose"
                    visible: root.stopped
                    Layout.fillWidth: true
                    type: TextButton.Tonal
                    text: qsTr("Fermer")
                    verticalPadding: Appearance.padding.normal
                    onClicked: Bridge.action("linkTransferDismiss", {})
                }
            }
        }
    }
}
