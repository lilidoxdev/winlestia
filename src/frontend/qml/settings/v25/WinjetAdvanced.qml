import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import "../../winjets"

// Ce que la galerie de la page ne fait pas : importer un ZIP et régler les Winjets posés (logique de PageWinjets).
ColumnLayout {
    id: box

    // Chemin du ZIP en cours d’inspection (confirmation affichée tant que `lastImport` le décrit).
    property string inspectedPath: ""
    // Après une importation réussie, pose aussitôt le paquet sur le bureau.
    property string addAfterImport: ""
    property string openSettings: Bridge.winjets.pendingSettings

    readonly property var imported: Bridge.winjets.lastImport
    readonly property bool confirming: inspectedPath !== "" && imported.inspect === true && imported.ok === true
    readonly property var pack: imported.package ?? ({})

    function inspectFile(url: string): void {
        inspectedPath = url;
        Bridge.winjets.inspect(url);
    }

    function pick(): void {
        const path = Bridge.winjets.pickPackage();
        if (path)
            inspectedPath = path;
    }

    spacing: Appearance.px(14)

    Connections {
        target: Bridge.winjets

        function onImportChanged(): void {
            const last = Bridge.winjets.lastImport;
            if (box.addAfterImport !== "" && last.ok === true && last.inspect !== true) {
                Bridge.winjets.add(last.packageId || box.addAfterImport);
                box.addAfterImport = "";
                box.inspectedPath = "";
            }
        }
        function onSettingsRequested(id: string): void {
            box.openSettings = id;
        }
    }

    Card {
        Heading {
            title: qsTr("Importer un Winjet")
        }
        Rectangle {
            objectName: "winjetsDropZone"
            Layout.fillWidth: true
            implicitHeight: drop.implicitHeight + Appearance.px(32)
            radius: Appearance.px(14)
            color: dropArea.containsDrag ? Qt.alpha(Colours.palette.m3primary, 0.14) : "transparent"
            border.width: 2
            border.color: dropArea.containsDrag ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3onSurface, 0.2)

            DropArea {
                id: dropArea

                anchors.fill: parent
                onEntered: drag => drag.accepted = drag.hasUrls
                onDropped: event => {
                    if (event.hasUrls && event.urls.length > 0)
                        box.inspectFile(event.urls[0].toString());
                }
            }
            ColumnLayout {
                id: drop

                anchors.left: parent.left
                anchors.right: parent.right
                anchors.verticalCenter: parent.verticalCenter
                anchors.margins: Appearance.px(16)
                spacing: Appearance.px(10)

                T {
                    Layout.fillWidth: true
                    horizontalAlignment: Text.AlignHCenter
                    text: qsTr("Dépose un fichier .zip ici")
                    secondary: true
                }
                Btn {
                    objectName: "winjetsPickButton"
                    Layout.alignment: Qt.AlignHCenter
                    icon: "upload_file"
                    text: qsTr("Choisir un fichier")
                    onClicked: box.pick()
                }
            }
        }
        T {
            Layout.fillWidth: true
            visible: box.inspectedPath !== "" && box.imported.ok === false
            text: (box.imported.errors ?? []).join("\n")
            color: Colours.palette.m3error
        }
        // Confirmation : aperçu, nom, auteur déclaré et accès réseau, avant toute installation.
        ColumnLayout {
            objectName: "winjetsConfirm"
            Layout.fillWidth: true
            visible: box.confirming
            spacing: Appearance.px(8)

            Image {
                Layout.preferredWidth: Appearance.px(160)
                Layout.preferredHeight: Appearance.px(100)
                source: box.pack.preview ? Bridge.winjets.fileUrl(box.pack.preview) : ""
                fillMode: Image.PreserveAspectFit
                visible: source != ""
            }
            Heading {
                title: qsTr(box.pack.name ?? "")
                hint: qsTr("Auteur déclaré : %1").arg(box.pack.author ?? "")
            }
            T {
                Layout.fillWidth: true
                text: (box.pack.network ?? []).length > 0 ? qsTr("Accès réseau : %1").arg(box.pack.network.join(", "))
                    : qsTr("Aucun accès réseau")
                secondary: true
            }
            T {
                Layout.fillWidth: true
                visible: box.imported.updated === true
                text: qsTr("Ce Winjet est déjà installé : l'importation le met à jour.")
            }
            Buttons {
                Btn {
                    objectName: "winjetsConfirmAdd"
                    primary: true
                    icon: "add"
                    text: qsTr("Ajouter au bureau")
                    onClicked: {
                        box.addAfterImport = box.pack.id ?? "";
                        Bridge.winjets.importPackage(box.inspectedPath);
                    }
                }
                Btn {
                    objectName: "winjetsConfirmImport"
                    icon: "download"
                    text: box.imported.updated === true ? qsTr("Mettre à jour") : qsTr("Importer")
                    onClicked: {
                        Bridge.winjets.importPackage(box.inspectedPath);
                        box.inspectedPath = "";
                    }
                }
                Btn {
                    text: qsTr("Annuler")
                    onClicked: box.inspectedPath = ""
                }
            }
        }
    }

    Card {
        Heading {
            title: qsTr("Sur le bureau")
            hint: Bridge.winjets.instances.length === 0 ? qsTr("Aucun Winjet sur le bureau pour le moment.") : ""
        }
        Repeater {
            model: Bridge.winjets.instances

            ColumnLayout {
                id: entry

                required property var modelData
                readonly property var info: {
                    Bridge.winjets.revision;
                    return Bridge.winjets.instance(modelData.id);
                }
                readonly property bool open: box.openSettings === modelData.id

                readonly property string instanceId: modelData.id

                objectName: "winjetInstance"
                Layout.fillWidth: true
                spacing: Appearance.px(8)

                Field {
                    title: qsTr(entry.info.packageName ?? entry.modelData.packageId)
                    opacity: entry.modelData.hidden ? 0.6 : 1

                    Btn {
                        icon: entry.modelData.hidden ? "visibility" : "visibility_off"
                        Accessible.name: entry.modelData.hidden ? qsTr("Afficher") : qsTr("Masquer")
                        onClicked: Bridge.winjets.setHidden(entry.modelData.id, !entry.modelData.hidden)
                    }
                    Btn {
                        icon: "tune"
                        selected: entry.open
                        Accessible.name: qsTr("Réglages")
                        onClicked: box.openSettings = entry.open ? "" : entry.modelData.id
                    }
                    Btn {
                        icon: "system_update_alt"
                        Accessible.name: qsTr("Mettre à jour")
                        onClicked: box.pick()
                    }
                    Btn {
                        icon: "delete"
                        Accessible.name: qsTr("Retirer")
                        onClicked: Bridge.winjets.remove(entry.modelData.id)
                    }
                }
                Loader {
                    Layout.fillWidth: true
                    active: entry.open
                    visible: active
                    sourceComponent: WinjetSettingsForm {
                        inst: entry.info
                    }
                }
            }
        }
    }
}
