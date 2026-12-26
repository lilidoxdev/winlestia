import QtQuick
import QtQuick.Layouts
import qs.config

// Grille qui perd des colonnes quand la place manque (largeur minimale par colonne).
GridLayout {
    id: grid

    property int count: 2
    property real min: 300
    property real gap: 14
    // Poids relatifs des colonnes quand elles sont toutes présentes, ex. [1.6, 1].
    property var weights: []

    // Jamais de carte orpheline : on descend au premier nombre de colonnes qui divise le total.
    function even(fit: int): int {
        while (fit > 1 && count % fit !== 0)
            fit--;
        return fit;
    }

    function reweigh(): void {
        for (let i = 0; i < children.length; i++) {
            const c = children[i];
            c.Layout.fillWidth = true;
            c.Layout.minimumWidth = 0;
            c.Layout.preferredWidth = 100 * (columns === count ? (weights[i % count] ?? 1) : 1);
        }
    }

    Layout.fillWidth: true
    columns: even(Math.max(1, Math.min(count, Math.floor((width + Appearance.px(gap)) / (Appearance.px(min) + Appearance.px(gap))))))
    columnSpacing: Appearance.px(gap)
    rowSpacing: Appearance.px(gap)
    uniformCellWidths: weights.length === 0
    onColumnsChanged: reweigh()
    onChildrenChanged: reweigh()
    Component.onCompleted: reweigh()
}
