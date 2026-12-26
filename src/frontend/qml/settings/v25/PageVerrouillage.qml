import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."
import ".."
import "../IdleTime.js" as IdleTime

Page {
    id: page

    readonly property var cfg: Bridge.settings.lock ?? ({})
    readonly property var lockState: Bridge.lock ?? ({})
    readonly property bool hasPassword: cfg.hasPassword ?? false
    readonly property bool lockEnabled: cfg.enabled ?? false
    readonly property int idle: cfg.idleSeconds ?? 0
    readonly property var shortcut: Array.from(Bridge.settings.shortcuts ?? []).find(s => s.id === "lock")
    property int lastIdle: IdleTime.DEFAULT_SECONDS
    property bool editing: false
    property bool other: false
    property string localError
    property bool firstPassword: false
    property int shownSeq: -1
    readonly property string resultText: localError !== "" ? localError
        : lockState.passwordResult === "ok" ? qsTr("Mot de passe enregistré")
        : lockState.passwordResult === "wrong" ? qsTr("Mot de passe actuel incorrect")
        : lockState.passwordResult === "invalid" ? qsTr("4 caractères minimum") : ""

    function lockSet(args: var): void {
        Bridge.action("lockSettings", args);
    }

    function setIdle(seconds: int): void {
        const n = IdleTime.normalize(0, seconds);
        lastIdle = n.total;
        lockSet({
            idleSeconds: n.total
        });
    }

    function submit(): void {
        localError = "";
        if (first.text !== second.text)
            localError = qsTr("Les deux mots de passe ne correspondent pas");
        else if (first.text.length < 4)
            localError = qsTr("4 caractères minimum");
        if (localError !== "")
            return;
        firstPassword = !hasPassword;
        Bridge.action("lockSetPassword", {
            current: current.text,
            password: first.text
        });
        current.text = first.text = second.text = "";
    }

    pageId: "verrouillage"
    resetText:
        qsTr("L’écran de verrouillage Winlestia sera désactivé, ainsi que le verrouillage quand tu t’absentes. Ton mot de passe reste.")
    title: qsTr("Verrouillage")
    subtitle: qsTr("Un écran à tes couleurs quand tu t’absentes.")
    onIdleChanged: if (idle > 0)
        lastIdle = idle
    Component.onCompleted: if (idle > 0)
        lastIdle = idle

    Connections {
        target: Bridge

        function onLockChanged(): void {
            const seq = page.lockState.passwordSeq ?? 0;
            if (seq === page.shownSeq)
                return;
            page.shownSeq = seq;
            page.localError = "";
            // Premier mot de passe enregistré : on active le verrouillage.
            if (page.firstPassword && page.lockState.passwordResult === "ok")
                page.lockSet({
                    enabled: true
                });
            page.firstPassword = false;
        }
    }

    Columns {
        count: 2
        min: 250
        weights: [1.6, 1]

        Wall {
            Layout.preferredHeight: Appearance.px(336)
            Layout.fillHeight: true
            radius: Appearance.px(24)

            Column {
                anchors.centerIn: parent
                spacing: Appearance.px(10)

                StyledText {
                    anchors.horizontalCenter: parent.horizontalCenter
                    text: "12:34"
                    font.pointSize: Appearance.px(64) * 0.75
                    font.weight: Font.Bold
                    color: Colours.palette.m3onSurface
                }
                T {
                    anchors.horizontalCenter: parent.horizontalCenter
                    objectName: "lockDate"
                    text: new Date().toLocaleDateString(Qt.locale(Bridge.language || "en"), "dddd d MMMM")
                    wrapMode: Text.NoWrap
                }
                Pane {
                    anchors.horizontalCenter: parent.horizontalCenter
                    width: Appearance.px(248)
                    height: Appearance.px(46)
                    radius: height / 2

                    Row {
                        anchors.centerIn: parent
                        spacing: Appearance.px(10)

                        I {
                            text: "lock"
                        }
                        T {
                            anchors.verticalCenter: parent.verticalCenter
                            text: qsTr("Mot de passe")
                            wrapMode: Text.NoWrap
                        }
                    }
                }
            }
        }

        Card {
            Layout.fillHeight: true

            SwitchRow {
                objectName: "lockEnabled"
                title: qsTr("Écran Winlestia")
                hint: qsTr("En plus de celui de Windows")
                value: page.lockEnabled
                usable: page.hasPassword
                onToggled: v => page.lockSet({
                    enabled: v
                })
            }
            Heading {
                title: qsTr("Mot de passe")
                hint: page.hasPassword ? qsTr("Défini. Il reste sur ton PC.") : qsTr("Pas encore défini.")
            }
            Btn {
                objectName: "passwordEdit"
                icon: "key"
                text: page.hasPassword ? qsTr("Changer") : qsTr("Définir")
                selected: page.editing
                onClicked: page.editing = !page.editing
            }
            Input {
                id: current

                objectName: "passwordCurrent"
                visible: page.editing && page.hasPassword
                secret: true
                placeholder: qsTr("Mot de passe actuel")
            }
            Input {
                id: first

                objectName: "passwordNew"
                visible: page.editing
                secret: true
                placeholder: qsTr("Nouveau mot de passe")
            }
            Input {
                id: second

                objectName: "passwordConfirm"
                visible: page.editing
                secret: true
                placeholder: qsTr("Confirmer")
                onAccepted: page.submit()
            }
            Btn {
                objectName: "passwordSave"
                visible: page.editing
                primary: true
                text: qsTr("Enregistrer")
                onClicked: page.submit()
            }
            T {
                visible: page.editing && text !== ""
                text: page.resultText
                size: 13
                color: page.localError === "" && page.lockState.passwordResult === "ok" ? Colours.palette.m3primary
                    : Colours.palette.m3error
            }
            Heading {
                title: qsTr("Essayer")
            }
            Btn {
                objectName: "lockNow"
                primary: true
                icon: "lock"
                text: qsTr("Verrouiller maintenant")
                enabled: page.hasPassword && page.lockEnabled
                onClicked: Bridge.action("lockNow", {})
            }
        }
    }

    Card {
        SwitchRow {
            objectName: "lockIdle"
            title: qsTr("Verrouiller quand je m’absente")
            hint: qsTr("Sans souris ni clavier")
            value: page.idle > 0
            usable: page.hasPassword && page.lockEnabled
            onToggled: v => page.lockSet({
                idleSeconds: v ? page.lastIdle : 0
            })
        }
        Segments {
            visible: page.idle > 0
            name: "lockDelay"
            model: [1, 5, 10, 30].map(m => ({value: m * 60, label: qsTr("%1 min").arg(m)})).concat([{value: -1, label: qsTr("Autre…")}])
            current: page.other || ![60, 300, 600, 1800].includes(page.idle) ? -1 : page.idle
            onChosen: v => {
                seconds.dirty = false;
                page.other = v < 0;
                if (v > 0)
                    page.setIdle(v);
            }
        }
        Input {
            id: seconds

            // Validé sur Entrée, à la perte de focus et à la fermeture ; une seule fois, borné puis réaffiché.
            property bool dirty: false

            function commit(): void {
                if (!dirty || page.idle <= 0)
                    return;
                dirty = false;
                const typed = parseInt(text);
                const total = isNaN(typed) ? page.idle : IdleTime.normalize(0, typed).total;
                text = String(total);
                if (total !== page.idle)
                    page.setIdle(total);
            }

            objectName: "lockSeconds"
            visible: page.idle > 0 && (page.other || ![60, 300, 600, 1800].includes(page.idle))
            text: String(page.idle)
            placeholder: qsTr("Secondes (30 à 86 400), puis Entrée")
            onAccepted: commit()
            onVisibleChanged: if (!visible)
                commit()
            Component.onDestruction: commit()

            Connections {
                target: seconds.field

                function onTextEdited(): void {
                    seconds.dirty = true;
                }
                function onEditingFinished(): void {
                    seconds.commit();
                }
            }
            Connections {
                target: page

                function onIdleChanged(): void {
                    seconds.dirty = false;
                    seconds.text = String(page.idle);
                }
            }
        }
    }

    Card {
        objectName: "lockShortcutCard"

        Field {
            title: qsTr("Raccourci")
            hint: qsTr("Se change aussi dans Raccourcis")

            KeyCaps {
                combo: page.shortcut?.combo ?? ""
            }
        }
    }

    Card {
        Field {
            title: qsTr("À savoir")
            hint: qsTr("Il faut un mot de passe pour l’activer. Ta session Windows garde le sien.")

            I {
                text: "info"
            }
        }
    }
}
