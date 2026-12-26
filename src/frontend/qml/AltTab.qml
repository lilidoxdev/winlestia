// Alt+Tab de Winlestia, vue « Scène » : la fenêtre choisie en grand, son titre, puis la bande de toutes les fenêtres.
// Chargée d'avance mais cachée : au repos, aucun délégué, aucune animation, aucune miniature. Elle ne prend jamais le focus : le
// clavier est tenu par le moteur. Les miniatures sont dessinées par DWM au-dessus de cette fenêtre : tout le reste est autour.
// Le fond couvre tout l'écran et reste opaque quel que soit le style de verre ; toutes les couleurs sont donc pleines.
import QtQuick
import QtQuick.Window
import qs.components
import qs.services
import qs.config

Window {
    id: root
    objectName: "altTab"
    title: "Winlestia · Alt+Tab"
    transientParent: null
    color: "transparent"
    flags: Qt.Tool | Qt.FramelessWindowHint | Qt.WindowStaysOnTopHint | Qt.NoDropShadowWindowHint | Qt.WindowDoesNotAcceptFocus

    readonly property var session: Bridge.altTab
    readonly property var area: session.area
    x: area.x
    y: area.y
    width: Math.max(1, area.width)
    height: Math.max(1, area.height)
    visible: session.shown

    readonly property var items: session.shown ? session.items : []
    readonly property int count: items.length
    readonly property var current: items[session.index] ?? null
    // Toutes les cotes suivent le petit côté de l'écran (la maquette est en centièmes de hauteur).
    readonly property real u: Math.min(width, height) / 100
    readonly property real minAspect: 0.6
    readonly property real maxAspect: 2.4
    readonly property real plainAspect: 1.45
    readonly property real maxZoom: 1.5
    readonly property real veil: 0.76      // contraste du texte garanti sur n'importe quel fond d'écran
    readonly property real lightVeil: 0.42
    readonly property real points: 0.75    // px logiques -> points

    readonly property color base: Colours.surfaceBase
    readonly property color card: Colours.solid(Colours.palette.m3surfaceContainer)
    readonly property color well: Colours.solid(Colours.palette.m3surfaceContainerHigh)
    readonly property color ink: Colours.solid(Colours.palette.m3onSurface)
    readonly property color mute: Colours.solid(Colours.palette.m3onSurfaceVariant)
    readonly property color accent: Colours.solid(Colours.palette.m3primary)
    readonly property color edge: Qt.alpha(ink, 0.12)

    // Image du fond d'écran de ce moniteur, déjà floutée pour le verre : aucune à calculer ici.
    readonly property var backdrop: {
        if (!session.shown || !Colours.glassActive)
            return null;
        const all = Bridge.glassBackdrops ?? ({});
        for (const name in all)
            if (all[name].x === area.x && all[name].y === area.y && all[name].w === area.width)
                return all[name];
        return all[Screen.name] ?? null;
    }

    function iconOf(item) {
        return item && item.iconId ? Bridge.iconUrl(item.iconId, Bridge.iconRevision) : "";
    }

    // Bande : hauteur commune réduite par pas jusqu'à un minimum, puis défilement par vignettes entières.
    readonly property real sideMargin: Math.round(3 * u)
    readonly property real plate: Math.max(4, Math.round(0.6 * u))
    readonly property real smallIcon: Math.max(20, Math.round(3.2 * u))
    readonly property real stripGap: Math.round(1.6 * u)
    readonly property var strip: {
        const avail = width - sideMargin * 2;
        const least = Math.max(56, Math.round(7 * u));
        const step = Math.max(1, Math.round(u));
        const narrow = smallIcon * 3 + plate * 2;    // l'icône au centre et la croix à côté
        let th = Math.max(least, Math.round(13 * u));
        for (;;) {
            const widths = [], xs = [];
            let total = -stripGap;
            for (const item of items) {
                const a = item.minimized || !(item.w > 0) || !(item.h > 0) ? plainAspect : item.w / item.h;
                const w = Math.max(narrow, Math.round(th * Math.max(minAspect, Math.min(maxAspect, a))) + plate * 2);
                xs.push(total + stripGap);
                widths.push(w);
                total += stripGap + w;
            }
            if (total <= avail || th <= least)
                return {th: th, avail: avail, widths: widths, xs: xs, total: total};
            th = Math.max(least, th - step);
        }
    }
    property int first: 0
    function lastFrom(start) {
        let last = start;
        while (last + 1 < strip.xs.length && strip.xs[last + 1] + strip.widths[last + 1] - strip.xs[start] <= strip.avail)
            last++;
        return last;
    }
    readonly property int last: lastFrom(Math.max(0, Math.min(first, count - 1)))
    readonly property real stripShift: count === 0 ? 0
        : sideMargin + Math.round((strip.avail - (strip.xs[last] + strip.widths[last] - (strip.xs[first] ?? 0))) / 2) -
            (strip.xs[first] ?? 0)
    function follow() {
        const at = session.index;
        let start = Math.max(0, Math.min(first, count - 1, at));
        while (count && at > lastFrom(start))
            start++;
        while (start > 0 && lastFrom(start - 1) === count - 1)
            start--;
        first = start;
    }

    // Hauteurs : grande vignette, titre, bande ; le vide se partage entre elles.
    readonly property real framePad: Math.max(6, Math.round(u))
    readonly property real titleHeight: Math.round(7 * u)
    readonly property real stripHeight: strip.th + plate * 2 + Math.round(u) + smallIcon
    readonly property real fullSlot: Math.min(Math.round(height * 0.6) + framePad * 2,
        height - Math.round(4 * u) * 2 - Math.round(5 * u) - stripHeight - titleHeight)
    // Portrait, vignettes bornées par la largeur : héros, titre et bande forment un groupe, centré pour une fenêtre 16:9. Titre et
    // bande ne bougent pas quand la sélection change ; une vignette plus haute grandit vers le haut.
    readonly property real groupGap: Math.round(3 * u)
    readonly property real wideHeight: Math.round(width * 0.8 * 9 / 16)
    readonly property bool grouped: height > width && wideHeight < fullSlot
    readonly property real heroTop: Math.round(5 * u)
    readonly property real slotHeight: grouped
        ? Math.min(fullSlot, Math.round((height + wideHeight - titleHeight - stripHeight - groupGap * 2) / 2) - heroTop) : fullSlot
    readonly property real stripTop: grouped
        ? heroTop + slotHeight + titleHeight + groupGap * 2 : height - Math.round(4 * u) - stripHeight
    readonly property real titleTop: heroTop + slotHeight
        + (grouped ? groupGap : Math.round((stripTop - heroTop - slotHeight - titleHeight) / 2))
    // Place d'une vignette dans la case : centrée, ou posée sur le titre quand le groupe est resserré.
    function heroY(h) {
        return heroTop + (slotHeight - h) / (grouped ? 1 : 2);
    }

    // Rectangle de la grande miniature ; null pour une fenêtre réduite ou sans taille.
    readonly property var fit: {
        const item = current;
        if (!item || item.minimized || !(item.w > 0) || !(item.h > 0))
            return null;
        const s = Math.min((width * 0.8 - framePad * 2) / item.w, (slotHeight - framePad * 2) / item.h, maxZoom / Screen.devicePixelRatio);
        const w = item.w * s, h = item.h * s;
        return {x: (width - w) / 2, y: heroY(h + framePad * 2) + framePad, w: w, h: h};
    }
    property bool refused: false
    readonly property bool iconHero: !!current && (!fit || refused)
    readonly property real iconFrameHeight: Math.min(slotHeight, (width * 0.8) / plainAspect)

    property real t: 1
    property var anchor: null

    // Un seul placement par image, après que la disposition s'est posée.
    function schedule() {
        Qt.callLater(root.placeAll);
    }
    function placeAll() {
        if (!session.shown)
            return;
        const at = fit;
        if (at) {
            refused = !session.placeHero(root, current.hwnd, at.x, at.y, at.w, at.h, t);
        } else {
            refused = false;
            session.dropHero();
        }
        var batch = [], cards = [];
        for (var i = 0; i < repeater.count; i++) {
            var card = repeater.itemAt(i);
            if (!card)
                continue;
            if (!card.inView || card.modelData.minimized) {
                session.remove(card.modelData.hwnd);
                card.preview = false;
                continue;
            }
            // Proportions conservées dans la case.
            var box = card.box, w = Math.max(1, card.modelData.w || 1), h = Math.max(1, card.modelData.h || 1);
            var scale = Math.min(box.width / w, box.height / h), pos = box.mapToItem(null, 0, 0);
            batch.push([card.modelData.hwnd, pos.x + (box.width - w * scale) / 2, pos.y + (box.height - h * scale) / 2,
                w * scale, h * scale, t]);
            cards.push(card);
        }
        var ok = session.placeMany(root, batch);
        for (var k = 0; k < cards.length; k++)
            cards[k].preview = !!(ok && ok[k]);
    }
    function pointer(item, x, y, hwnd) {
        // La sélection ne suit qu'une souris qui bouge : ni à l'ouverture, ni quand la bande défile sous elle.
        const at = item.mapToItem(null, x, y);
        if (anchor === null) {
            anchor = at;
        } else if (Math.abs(at.x - anchor.x) + Math.abs(at.y - anchor.y) > 3) {
            anchor = at;
            session.hover(hwnd);
        }
    }

    Anim {
        id: appear
        target: root
        property: "t"
        from: 0
        to: 1
        duration: Appearance.anim.durations.small / 2
        easing.bezierCurve: Appearance.anim.curves.emphasized
    }
    onTChanged: schedule()
    onItemsChanged: {
        follow();
        schedule();
    }
    onStripChanged: {
        follow();
        schedule();
    }
    onFitChanged: schedule()
    onFirstChanged: schedule()
    onStripShiftChanged: schedule()
    onVisibleChanged: {
        appear.stop();
        anchor = null;
        if (!visible) {
            first = 0;
            refused = false;
            return;
        }
        t = 1;
        if (!Appearance.reducedMotion)
            appear.start();
        follow();
        schedule();
    }
    onScreenChanged: schedule()
    onClosing: event => {
        event.accepted = false;
        session.cancel();
    }
    Component.onCompleted: session.attach()
    Connections {
        target: root.session
        function onIndexChanged() {
            root.follow();
            root.schedule();
        }
    }

    Item {
        anchors.fill: parent
        opacity: root.t

        Rectangle {
            objectName: "altTabBackdrop"
            anchors.fill: parent
            color: root.base
        }
        // Sans image (verre coupé, effets réduits) : un dégradé discret des couleurs de la palette.
        Rectangle {
            anchors.fill: parent
            visible: !picture.visible
            gradient: Gradient {
                GradientStop { position: 0; color: Qt.tint(root.base, Qt.alpha(Colours.solid(Colours.palette.m3primary), 0.14)) }
                GradientStop { position: 0.55; color: root.base }
                GradientStop { position: 1; color: Qt.tint(root.base, Qt.alpha(Colours.solid(Colours.palette.m3tertiary), 0.12)) }
            }
        }
        Image {
            id: picture
            objectName: "altTabPicture"
            anchors.fill: parent
            visible: status === Image.Ready
            cache: false
            source: root.backdrop ? root.backdrop.url : ""
        }
        // Voile léger en haut et autour du héros, qui se renforce sans palier jusqu'au titre.
        Rectangle {
            id: shade
            objectName: "altTabVeil"
            anchors.fill: parent
            visible: picture.visible
            readonly property color tone: Qt.tint(root.base, Qt.alpha(Colours.solid(Colours.palette.m3primary), 0.06))
            readonly property real full: Math.min(1, root.titleTop / Math.max(1, root.height))
            readonly property real start: Math.min(full, (root.heroTop + root.slotHeight -
                (root.grouped ? root.wideHeight : root.slotHeight) * 0.5) /
                Math.max(1, root.height))
            function at(share) {
                return start + (full - start) * share;
            }
            function mix(share) {
                return Qt.alpha(tone, root.lightVeil + (root.veil - root.lightVeil) * share);
            }
            gradient: Gradient {
                GradientStop { position: 0; color: shade.mix(0) }
                GradientStop { position: shade.at(0); color: shade.mix(0) }
                GradientStop { position: shade.at(0.25); color: shade.mix(0.16) }
                GradientStop { position: shade.at(0.5); color: shade.mix(0.5) }
                GradientStop { position: shade.at(0.75); color: shade.mix(0.84) }
                GradientStop { position: shade.at(1); color: shade.mix(1) }
                GradientStop { position: 1; color: shade.mix(0.9) }
            }
        }
        MouseArea {
            anchors.fill: parent
            acceptedButtons: Qt.AllButtons
            onClicked: root.session.cancel()
        }

        Item {
            id: hero
            visible: !!root.current
            width: root.iconHero ? Math.round(root.iconFrameHeight * root.plainAspect) : (root.fit?.w ?? 0) + root.framePad * 2
            height: root.iconHero ? root.iconFrameHeight : (root.fit?.h ?? 0) + root.framePad * 2
            x: (root.width - width) / 2
            y: root.heroY(height)

            // Ombre douce par couches : aucun effet graphique à calculer.
            Repeater {
                model: root.current ? 8 : 0
                Rectangle {
                    required property int index
                    readonly property real spread: (index + 1) * root.u * 0.55
                    x: -spread
                    y: -spread + root.u * 2
                    width: hero.width + spread * 2
                    height: hero.height + spread * 2
                    radius: root.u * 2 + spread
                    color: Qt.alpha(Colours.solid(Colours.palette.m3shadow), Colours.light ? 0.018 : 0.05)
                }
            }
            Rectangle {
                objectName: "altTabFrame"
                anchors.fill: parent
                radius: root.u * 2
                color: root.card
                border.width: 1
                border.color: root.edge
            }
            MouseArea {
                anchors.fill: parent
                acceptedButtons: Qt.LeftButton | Qt.MiddleButton | Qt.RightButton   // droit : avalé
                onClicked: mouse => {
                    if (mouse.button === Qt.MiddleButton)
                        root.session.closeWindow(root.current.hwnd);
                    else if (mouse.button === Qt.LeftButton)
                        root.session.commit(root.current.hwnd);
                }
            }
            Item {
                objectName: "altTabHeroIcon"
                anchors.fill: parent
                visible: root.iconHero
                Image {
                    id: heroImage
                    objectName: "altTabAppIcon"
                    anchors.centerIn: parent
                    width: Math.round(root.u * 16)
                    height: width
                    sourceSize: Qt.size(width * 2, height * 2)
                    source: root.iconHero ? root.iconOf(root.current) : ""
                }
                MaterialIcon {
                    anchors.centerIn: parent
                    visible: heroImage.status !== Image.Ready
                    text: "web_asset"
                    font.pointSize: Math.max(1, root.u * 10 * root.points)
                    color: root.mute
                }
            }
        }

        Row {
            id: caption
            objectName: "altTabTitle"
            visible: !!root.current
            anchors.horizontalCenter: parent.horizontalCenter
            y: root.titleTop
            height: root.titleHeight
            spacing: Math.round(root.u * 1.8)

            Image {
                id: captionIcon
                objectName: "altTabAppIcon"
                anchors.verticalCenter: parent.verticalCenter
                visible: status === Image.Ready
                width: Math.round(root.u * 6)
                height: width
                sourceSize: Qt.size(width * 2, height * 2)
                source: root.iconOf(root.current)
            }
            Column {
                anchors.verticalCenter: parent.verticalCenter
                readonly property real widest: root.width * 0.6 - captionIcon.width - caption.spacing
                StyledText {
                    width: Math.min(implicitWidth, parent.widest)
                    elide: Text.ElideRight
                    textFormat: Text.PlainText
                    text: root.current ? root.current.title || root.current.app : ""
                    font.pointSize: Math.max(Appearance.font.size.larger, root.u * 3 * root.points)
                    font.weight: Font.DemiBold
                    color: root.ink
                }
                StyledText {
                    width: Math.min(implicitWidth, parent.widest)
                    elide: Text.ElideRight
                    textFormat: Text.PlainText
                    text: root.current?.app ?? ""
                    font.pointSize: Math.max(Appearance.font.size.small, root.u * 1.7 * root.points)
                    color: root.mute
                }
            }
        }

        Repeater {
            id: repeater
            model: root.items
            onItemAdded: root.schedule()

            delegate: Item {
                id: entry
                required property var modelData
                required property int index
                readonly property bool inView: index >= root.first && index <= root.last
                readonly property bool selected: index === root.session.index
                property bool preview: false
                property alias box: thumb
                objectName: "altTabCard"
                visible: inView
                x: root.stripShift + (root.strip.xs[index] ?? 0)
                y: root.stripTop
                width: root.strip.widths[index] ?? 1
                height: root.stripHeight

                // Contour épais de la sélection.
                Rectangle {
                    readonly property real ring: entry.selected ? Math.max(2, Math.round(root.u * 0.35)) : 0
                    x: -ring
                    y: -ring
                    width: entry.width + ring * 2
                    height: root.strip.th + root.plate * 2 + ring * 2
                    radius: root.u * 1.2 + ring
                    objectName: "altTabPlate"
                    color: entry.selected ? root.accent : root.card
                    border.width: entry.selected ? 0 : 1
                    border.color: root.edge
                }
                MouseArea {
                    anchors.fill: parent
                    hoverEnabled: true
                    acceptedButtons: Qt.LeftButton | Qt.MiddleButton | Qt.RightButton   // droit : avalé
                    onPositionChanged: mouse => root.pointer(this, mouse.x, mouse.y, entry.modelData.hwnd)
                    onClicked: mouse => {
                        if (mouse.button === Qt.MiddleButton)
                            root.session.closeWindow(entry.modelData.hwnd);
                        else if (mouse.button === Qt.LeftButton)
                            root.session.commit(entry.modelData.hwnd);
                    }
                }
                Rectangle {
                    id: thumb
                    x: root.plate
                    y: root.plate
                    width: parent.width - root.plate * 2
                    height: root.strip.th
                    radius: root.u * 0.6
                    color: root.well

                    // Fenêtre réduite ou miniature refusée : l'icône.
                    Image {
                        id: bigIcon
                        objectName: "altTabAppIcon"
                        anchors.centerIn: parent
                        visible: !entry.preview && status === Image.Ready
                        width: Math.round(root.strip.th * 0.42)
                        height: width
                        sourceSize: Qt.size(width * 2, height * 2)
                        source: root.iconOf(entry.modelData)
                    }
                    MaterialIcon {
                        anchors.centerIn: parent
                        visible: !entry.preview && bigIcon.status !== Image.Ready
                        text: "web_asset"
                        font.pointSize: Math.max(1, root.strip.th * 0.3 * root.points)
                        color: root.mute
                    }
                }
                Image {
                    id: badge
                    objectName: "altTabAppIcon"
                    anchors.horizontalCenter: parent.horizontalCenter
                    anchors.bottom: parent.bottom
                    width: root.smallIcon
                    height: width
                    sourceSize: Qt.size(width * 2, height * 2)
                    source: root.iconOf(entry.modelData)
                }
                // Sur la ligne de l'icône : DWM recouvrirait tout ce qui chevauche la miniature.
                Rectangle {
                    objectName: "altTabClose"
                    visible: entry.selected
                    anchors.left: badge.right
                    anchors.leftMargin: root.plate
                    anchors.verticalCenter: badge.verticalCenter
                    width: root.smallIcon
                    height: width
                    radius: width / 2
                    color: closeArea.containsMouse ? Colours.solid(Colours.palette.m3error) : root.card
                    MaterialIcon {
                        anchors.centerIn: parent
                        text: "close"
                        font.pointSize: Math.max(1, root.smallIcon * 0.55 * root.points)
                        color: closeArea.containsMouse ? Colours.solid(Colours.palette.m3onError) : root.ink
                    }
                    MouseArea {
                        id: closeArea
                        anchors.fill: parent
                        hoverEnabled: true
                        onClicked: root.session.closeWindow(entry.modelData.hwnd)
                    }
                }
            }
        }
    }
}
