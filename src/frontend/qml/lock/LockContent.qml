import QtQuick
import QtQuick.Layouts
import qs.components
import qs.config

// Trois colonnes : météo / fetch / média, centre (horloge, avatar, mot de passe), ressources / notifications.
RowLayout {
    id: root

    property real screenHeight: 1440
    property real screenWidth: 2560
    readonly property real centerWidthBase: 600
    // Proportionnelle à l'écran (Bridge.uiScale) ; les valeurs issues d'Appearance sont déjà mises à l'échelle, seuls les littéraux
    // l'utilisent.
    // Une fenêtre de verrouillage par écran : échelle de SON écran (littéraux uniquement ; Appearance reste celle de l'écran du curseur).
    readonly property real centerScale: (Bridge.uiScale, Bridge.scaleForSize(screenWidth, screenHeight))

    readonly property real neededHeight: center.neededHeight

    function focusInput(): void {
        center.focusInput();
    }

    spacing: Appearance.spacing.large * 2

    // Entrée échelonnée après la métamorphose de la carte : colonne gauche, centre, colonne droite (0 → 3).
    readonly property real slideDistance: Appearance.padding.large * 2
    property real stage: 0
    function reveal(i: int): real {
        return Math.max(0, Math.min(1, stage - i));
    }

    SequentialAnimation {
        running: true

        PauseAnimation {
            duration: Appearance.anim.durations.expressiveFastSpatial
        }
        NumberAnimation {
            target: root
            property: "stage"
            to: 3
            duration: Appearance.anim.durations.expressiveEffects * 2
            easing.type: Easing.BezierSpline
            easing.bezierCurve: Appearance.anim.curves.standardDecel
        }
    }

    ColumnLayout {
        Layout.fillWidth: true
        Layout.fillHeight: true
        spacing: Appearance.spacing.normal
        opacity: root.reveal(0)
        transform: Translate {
            y: (1 - root.reveal(0)) * root.slideDistance
        }

        LockWeather {
            Layout.fillWidth: true
        }
        LockFetch {
            Layout.fillWidth: true
            Layout.fillHeight: true
        }
        LockMedia {
            Layout.fillWidth: true
        }
    }

    LockCenter {
        id: center

        Layout.preferredWidth: root.centerWidthBase * root.centerScale
        Layout.fillWidth: false
        Layout.fillHeight: true
        centerScale: root.centerScale
        opacity: root.reveal(1)
        transform: Translate {
            y: (1 - root.reveal(1)) * root.slideDistance
        }
    }

    ColumnLayout {
        Layout.fillWidth: true
        Layout.fillHeight: true
        spacing: Appearance.spacing.normal
        opacity: root.reveal(2)
        transform: Translate {
            y: (1 - root.reveal(2)) * root.slideDistance
        }

        LockResources {
            Layout.fillWidth: true
        }
        LockNotifs {
            Layout.fillWidth: true
            Layout.fillHeight: true
        }
    }
}
