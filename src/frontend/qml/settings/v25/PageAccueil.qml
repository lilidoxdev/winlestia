import QtQuick
import QtQuick.Layouts
import qs.components
import qs.components.controls
import qs.config
import qs.services
import "."

Page {
    id: page

    property bool styles: false
    readonly property var s: Bridge.settings
    // Styles : uniquement des préférences d'apparence existantes.
    readonly property var presets: [
        {id: "verre", label: qsTr("Verre"), hint: qsTr("Suit ton fond, doux et fluide"), mode: "auto", glass: "givre", motion: 1,
            accent: true},
        {id: "jour", label: qsTr("Plein jour"), hint: qsTr("Clair et transparent"), mode: "light", glass: "clair", motion: 1, accent: true},
        {id: "nuit", label: qsTr("Nuit"), hint: qsTr("Sombre, lisible partout"), mode: "dark", glass: "profond", motion: 0.5,
            accent: true},
        {id: "sobre", label: qsTr("Sobre"), hint: qsTr("Sans contour ni mouvement"), mode: "dark", glass: "actuel", motion: 0,
            accent: false}
    ]

    function apply(p: var): void {
        // Un second style garde l’état d’avant le premier.
        if (page.host && !page.host.styleBefore)
            page.host.styleBefore = {mode: Bridge.themeMode, glass: Bridge.glassStyle, motion: page.s.motionScale ?? 1,
                accent: page.s.accentBorders ?? true};
        page.write(p);
    }

    function undo(): void {
        if (!page.host?.styleBefore)
            return;
        page.write(page.host.styleBefore);
        page.host.styleBefore = null;
    }

    function write(p: var): void {
        Bridge.action("theme", {
            mode: p.mode,
            dark: p.mode === "dark"
        });
        page.pref("glassStyle", p.glass);
        page.pref("motion", p.motion);
        page.pref("accentBorders", p.accent);
    }

    pageId: "accueil"
    resettable: false
    title: qsTr("Que veux-tu changer ?")
    subtitle: qsTr("Clique sur un élément de ton bureau pour le régler.")

    Desk {
        id: desk
        dockHead: Appearance.px(19)

        Layout.fillWidth: true
        Layout.preferredHeight: Math.max(Appearance.px(280), Math.min(width * 0.56, Appearance.px(596)))
        radius: Appearance.px(24)
        panel: true
        clock: true
        leftRail: true
        rightRail: true

        Repeater {
            model: [
                {to: "panneaux", icon: "dashboard", label: qsTr("Panneaux"), x: 0.43, y: 0.30},
                {to: "panneaux", icon: "star", label: qsTr("Favoris"), x: 0.055, y: 0.60},
                {to: "panneaux", icon: "forum", label: qsTr("Réseaux"), x: 0.78, y: 0.28},
                {to: "fenetres", icon: "window", label: qsTr("Fenêtres"), x: 0.33, y: 0.50},
                {to: "bureau", icon: "widgets", label: qsTr("Winjets"), x: 0.68, y: 0.65},
                {to: "dock", icon: "call_to_action", label: qsTr("Dock"), x: 0.45, y: 0},
                {to: "bureau", icon: "wallpaper", label: qsTr("Fond d’écran"), x: 0.07, y: 0.10}
            ]

            Btn {
                required property var modelData

                objectName: "tag-" + modelData.icon
                // Les étiquettes restent entre les deux rails pour ne pas couvrir leurs icônes.
                x: Math.max(Appearance.px(48), Math.min(desk.width - width - Appearance.px(56), desk.width * modelData.x))
                // « Dock » est à cheval sur le bord supérieur du dock, dans la marge que `dockHead` lui réserve.
                y: modelData.to === "dock" ? desk.dockTop - height / 2 : desk.height * modelData.y
                primary: true
                icon: modelData.icon
                text: modelData.label
                onClicked: page.host?.go(modelData.to)
            }
        }
    }

    Columns {
        count: 3
        min: 220

        Repeater {
            model: [
                {to: "apparence", icon: "palette", title: qsTr("Thème"), hint: page.s.themeMode === "auto" || Bridge.themeMode === "auto"
                        ? qsTr("Suit ton fond d’écran") : Bridge.themeMode === "light" ? qsTr("Clair")
                        : Bridge.themeMode === "custom" ? qsTr("Mes couleurs") : qsTr("Sombre"), value: "", end: "chevron_right"},
                {to: "apparence", icon: "zoom_in", title: qsTr("Taille"), hint: qsTr("Adaptée à ton écran"),
                    value: qsTr("%1 %").arg(page.s.uiScalePercent ?? 100), end: ""},
                {to: "systeme", icon: "system_update_alt",
                    title: page.s.update?.status === "available" ? qsTr("Mise à jour") : qsTr("À jour"),
                    hint: qsTr("Version %1").arg(page.s.version ?? ""), value: "",
                    end: page.s.update?.status === "available" ? "chevron_right" : "check_circle"}
            ]

            QuickCard {
                required property var modelData

                objectName: "quick-" + modelData.icon
                icon: modelData.icon
                title: modelData.title
                hint: modelData.hint
                value: modelData.value
                end: modelData.end
                onClicked: page.host?.go(modelData.to)
            }
        }
    }

    QuickCard {
        objectName: "stylesRow"
        icon: "style"
        title: qsTr("Styles prêts à l’emploi")
        hint: qsTr("Change tout d’un coup. « Annuler le style » remet tes réglages d’avant tant que la fenêtre reste ouverte.")
        end: page.styles ? "expand_less" : "chevron_right"
        onClicked: page.styles = !page.styles
    }

    Btn {
        objectName: "styleUndo"
        visible: !!page.host?.styleBefore
        icon: "undo"
        text: qsTr("Annuler le style")
        onClicked: page.undo()
    }

    Columns {
        visible: page.styles
        count: 4
        min: 160
        gap: 12

        Repeater {
            model: page.presets

            Choice {
                id: preset

                required property var modelData

                objectName: "style-" + modelData.id
                title: modelData.label
                hint: modelData.hint
                selected: Bridge.themeMode === modelData.mode && Bridge.glassStyle === modelData.glass
                    && (page.s.accentBorders ?? true) === modelData.accent
                onPicked: page.apply(modelData)
                preview: Component {
                    Desk {
                        icons: 4
                        panel: true
                        tone: preset.modelData.mode === "auto" ? "" : preset.modelData.mode
                    }
                }
            }
        }
    }
}
