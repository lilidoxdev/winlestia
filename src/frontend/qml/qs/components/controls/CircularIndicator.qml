import ".."
import qs.services
import qs.config
import QtQuick
import QtQuick.Templates

BusyIndicator {
    id: root

    enum AnimType {
        Advance = 0,
        Retreat
    }

    enum AnimState {
        Stopped,
        Running,
        Completing
    }

    property real implicitSize: Appearance.font.size.normal * 3
    property real strokeWidth: Appearance.padding.small * 0.8
    property color fgColour: Colours.palette.m3primary
    property color bgColour: Colours.palette.m3secondaryContainer

    property int type: CircularIndicator.Advance
    readonly property alias progress: cycle.progress

    property real internalStrokeWidth: strokeWidth
    property int animState: CircularIndicator.Stopped

    // Rien ne s'anime hors écran (élément masqué ou fenêtre fermée).
    readonly property bool shown: visible && (Window.window?.visible ?? false)

    padding: 0
    implicitWidth: implicitSize
    implicitHeight: implicitSize

    Component.onCompleted: {
        if (running)
            animState = CircularIndicator.Running;
    }

    onRunningChanged: {
        if (running) {
            cycle.completion = 0;
            animState = CircularIndicator.Running;
        } else if (animState === CircularIndicator.Running) {
            animState = shown ? CircularIndicator.Completing : CircularIndicator.Stopped;
        }
    }

    onShownChanged: {
        if (!shown && animState === CircularIndicator.Completing)
            animState = CircularIndicator.Stopped;
    }

    states: State {
        name: "stopped"
        when: !root.running

        PropertyChanges {
            root.opacity: 0
            root.internalStrokeWidth: root.strokeWidth / 3
        }
    }

    transitions: Transition {
        enabled: root.shown

        Anim {
            properties: "opacity,internalStrokeWidth"
        }
    }

    // L'arc s'allonge (la tête avance) puis se raccourcit (la queue la rattrape) pendant que l'ensemble tourne.
    QtObject {
        id: cycle

        readonly property real minSweep: 0.05
        readonly property real span: 0.7

        property real head
        property real tail
        // Décalage accumulé : le cycle suivant repart là où la queue s'est arrêtée.
        property real offset
        property real spin
        property real completion

        readonly property real progress: (head + tail) / 2
        readonly property real sweep: (minSweep + (head - tail) * span) * (1 - completion)
        readonly property real start: offset + tail * span
    }

    contentItem: CircularProgress {
        anchors.fill: parent
        strokeWidth: root.internalStrokeWidth
        fgColour: root.fgColour
        bgColour: root.bgColour
        padding: root.padding
        startAngle: 0
        value: cycle.sweep
        // Retreat : mêmes mouvements en miroir (sens antihoraire).
        readonly property real turn: cycle.spin + cycle.start
        rotation: -90 + 360 * (root.type === CircularIndicator.Retreat ? -(turn + cycle.sweep) : turn)
    }

    SequentialAnimation {
        running: !Appearance.reducedMotion && root.shown && root.animState !== CircularIndicator.Stopped
        loops: Animation.Infinite

        PropertyAction {
            target: cycle
            property: "tail"
            value: 0
        }
        Anim {
            target: cycle
            property: "head"
            from: 0
            to: 1
            duration: Appearance.anim.durations.extraLarge
            easing.bezierCurve: Appearance.anim.curves.emphasized
        }
        Anim {
            target: cycle
            property: "tail"
            from: 0
            to: 1
            duration: Appearance.anim.durations.extraLarge
            easing.bezierCurve: Appearance.anim.curves.emphasized
        }
        ScriptAction {
            script: {
                cycle.offset = (cycle.offset + cycle.span) % 1;
                cycle.head = 0;
                cycle.tail = 0;
            }
        }
    }

    NumberAnimation {
        running: !Appearance.reducedMotion && root.shown && root.animState !== CircularIndicator.Stopped
        loops: Animation.Infinite
        target: cycle
        property: "spin"
        from: 0
        to: 1
        duration: Appearance.anim.durations.extraLarge * 2
    }

    Anim {
        running: root.animState === CircularIndicator.Completing
        target: cycle
        property: "completion"
        from: 0
        to: 1
        onFinished: {
            if (root.animState === CircularIndicator.Completing)
                root.animState = CircularIndicator.Stopped;
        }
    }
}
