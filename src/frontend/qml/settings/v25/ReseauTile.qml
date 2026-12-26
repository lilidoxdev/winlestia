import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import ".."
import "../.."
import "../../qs/components/controls/keys.js" as KeyNav

// Un réseau : logo, état, affichage dans le panneau de droite, puis ses actions.
Rectangle {
    id: tile

    property var net: ({})
    readonly property bool shown: net.enabled ?? false
    readonly property bool connected: net.connected ?? false
    readonly property bool busy: net.busy ?? false
    readonly property bool live: shown && connected
    readonly property bool muted: live && (net.muted ?? false)
    readonly property int count: net.count ?? 0
    readonly property string name: net.name ?? net.id ?? ""
    readonly property string state_: !shown ? qsTr("Retiré du panneau") : busy ? qsTr("Connexion…") : !connected ? qsTr("Non connecté")
        : count > 1 ? qsTr("%1 messages non lus").arg(count) : count === 1 ? qsTr("1 message non lu") : qsTr("Connecté")
    // Déconnexion en deux temps : le premier clic arme, le second efface la session.
    property bool armed: false

    function send(action: string, extra: var): void {
        Bridge.action(action, Object.assign({
            id: net.id
        }, extra ?? {}));
    }

    onConnectedChanged: armed = false
    onVisibleChanged: armed = false

    Layout.fillWidth: true
    Layout.fillHeight: true
    implicitHeight: body.implicitHeight + Appearance.px(24)
    radius: Appearance.px(18)
    color: Qt.alpha(Colours.palette.m3onSurface, shown ? 0.06 : 0.03)

    Timer {
        objectName: "socialDisarm-" + (tile.net.id ?? "")
        interval: 4000
        running: tile.armed
        onTriggered: tile.armed = false
    }

    // Pilule d'action qui sait passer au rouge (notifications coupées, déconnexion à confirmer).
    component Pill: Rectangle {
        id: pill

        property string icon
        property string text
        property string label: text
        property bool alarm: false
        readonly property color ink: alarm ? Colours.palette.m3error : Colours.palette.m3onSurface
        signal clicked

        function activate(): void {
            clicked();
        }

        implicitHeight: Appearance.px(38)
        implicitWidth: text === "" ? implicitHeight : row.implicitWidth + Appearance.px(28)
        radius: height / 2
        color: alarm ? Qt.alpha(Colours.palette.m3error, 0.16) : Qt.alpha(Colours.palette.m3onSurface, 0.11)
        border.width: alarm ? 1 : 0
        border.color: Colours.palette.m3error
        activeFocusOnTab: true
        Keys.onPressed: event => KeyNav.activate(event, activate)
        Accessible.role: Accessible.Button
        Accessible.name: label
        Accessible.onPressAction: activate()

        StateLayer {
            color: pill.ink
            function onClicked(): void {
                pill.activate();
            }
        }
        RowLayout {
            id: row

            anchors.centerIn: parent
            spacing: Appearance.px(7)

            I {
                visible: pill.icon !== ""
                text: pill.icon
                color: pill.ink
            }
            T {
                visible: pill.text !== ""
                Layout.fillWidth: false
                text: pill.text
                font.weight: Font.Medium
                color: pill.ink
            }
        }
        FocusRing {
            target: pill
            visible: pill.activeFocus
        }
    }

    ColumnLayout {
        id: body

        anchors.left: parent.left
        anchors.right: parent.right
        anchors.top: parent.top
        anchors.margins: Appearance.px(12)
        spacing: Appearance.px(10)

        RowLayout {
            Layout.fillWidth: true
            spacing: Appearance.px(12)

            Item {
                Layout.preferredWidth: Appearance.px(40)
                Layout.preferredHeight: Appearance.px(40)

                Image {
                    objectName: "socialLogo-" + (tile.net.id ?? "")
                    anchors.fill: parent
                    fillMode: Image.PreserveAspectFit
                    smooth: true
                    asynchronous: true
                    sourceSize.width: 96
                    sourceSize.height: 96
                    opacity: tile.shown ? 1 : 0.45
                    source: tile.net.id ? Bridge.localUrl(Bridge.assetRoot + "/social/" + tile.net.id + ".svg") : ""
                }
                Rectangle {
                    objectName: "socialMutedBadge-" + (tile.net.id ?? "")
                    visible: tile.muted
                    anchors.right: parent.right
                    anchors.bottom: parent.bottom
                    anchors.margins: -Appearance.px(4)
                    width: Appearance.px(20)
                    height: width
                    radius: width / 2
                    color: Colours.palette.m3error

                    I {
                        anchors.centerIn: parent
                        text: "notifications_off"
                        size: 13
                        color: Colours.palette.m3onError
                    }
                }
            }
            ColumnLayout {
                Layout.fillWidth: true
                spacing: Appearance.px(2)
                opacity: tile.shown ? 1 : 0.6

                T {
                    text: tile.name
                    size: 16
                    bold: true
                }
                T {
                    objectName: "socialState-" + (tile.net.id ?? "")
                    text: tile.state_
                    size: 13.5
                    secondary: true
                }
            }
            SettingsSwitch {
                objectName: "socialEnable-" + (tile.net.id ?? "")
                value: tile.shown
                accessibleName: qsTr("Afficher %1 dans le panneau de droite").arg(tile.name)
                focusRing.visible: true
                onToggled: tile.send("socialEnable", {
                    enabled: checked
                })
            }
        }

        RowLayout {
            Layout.fillWidth: true
            Layout.minimumHeight: Appearance.px(38)
            spacing: Appearance.px(8)

            Buttons {
                Btn {
                    objectName: "socialLogin-" + (tile.net.id ?? "")
                    visible: tile.shown && !tile.connected
                    enabled: !tile.busy
                    primary: true
                    text: qsTr("Se connecter")
                    Accessible.name: text + " : " + tile.name
                    onClicked: tile.send("socialLogin")
                }
                Btn {
                    objectName: "socialOpen-" + (tile.net.id ?? "")
                    visible: tile.live
                    icon: "open_in_new"
                    text: qsTr("Ouvrir")
                    Accessible.name: text + " : " + tile.name
                    onClicked: tile.send("socialOpen")
                }
                Pill {
                    objectName: "socialMute-" + (tile.net.id ?? "")
                    visible: tile.live
                    alarm: tile.muted
                    icon: tile.muted ? "notifications_off" : "notifications"
                    text: tile.muted ? qsTr("Coupées") : qsTr("Notifications")
                    label: qsTr("Notifications de %1").arg(tile.name)
                    Accessible.checkable: true
                    Accessible.checked: !tile.muted
                    onClicked: tile.send("socialMute", {
                        muted: !tile.muted
                    })
                }
            }
            Pill {
                id: logout

                property double armedAt: 0

                objectName: "socialLogout-" + (tile.net.id ?? "")
                Layout.alignment: Qt.AlignVCenter
                visible: tile.connected
                alarm: tile.armed
                icon: "logout"
                text: tile.armed ? qsTr("Confirmer ?") : ""
                label: (tile.armed ? qsTr("Confirmer ?") : qsTr("Se déconnecter")) + " " + tile.name
                onActiveFocusChanged: if (!activeFocus)
                    tile.armed = false
                onClicked: {
                    if (tile.armed) {
                        // Un double clic ou une touche maintenue ne confirme pas : la session serait effacée.
                        if (Date.now() - armedAt < 700)
                            return;
                        tile.armed = false;
                        tile.send("socialLogout");
                    } else {
                        forceActiveFocus();
                        armedAt = Date.now();
                        tile.armed = true;
                    }
                }

                HoverHandler {
                    id: hover
                }
                ShellToolTip {
                    visible: hover.hovered && !tile.armed
                    delay: 350
                    text: qsTr("Se déconnecter")
                }
            }
        }
    }
}
