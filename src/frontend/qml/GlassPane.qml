// Quad du shader glass.frag : jusqu'à six boîtes arrondies (raccords concaves) plus l'anneau du cadre, en px logiques.
import QtQuick
import qs.services

ShaderEffect {
    id: fx
    property var info: null
    property string level: "panel"
    property bool edge: true
    property bool hovered: false
    property real shadow: 0
    property point origin: Qt.point(0, 0)

    readonly property bool ready: backdrop.status === Image.Ready
    property real clarity: Bridge.glassClarity ?? 0
    readonly property var recipe: Colours.glassRecipe(level, clarity)

    readonly property var source: backdrop
    readonly property vector4d view: Qt.vector4d(width, height, origin.x, origin.y)
    readonly property vector4d screenSize: Qt.vector4d(info?.w ?? 1, info?.h ?? 1, 0, 0)
    readonly property color tint: recipe.tint
    readonly property vector4d tone: Qt.vector4d(recipe.gain, recipe.saturation, recipe.lift, recipe.bound)
    readonly property vector4d lens: Qt.vector4d(edge ? recipe.bezel : 0, edge ? recipe.shift : 0, edge ? recipe.rim : 0, shadow)
    readonly property vector4d flags: Qt.vector4d(Colours.light ? 1 : 0, hovered ? 1 : 0, recipe.glow, recipe.curve)
    readonly property color rimColor: recipe.rimColor

    // Anneau du cadre : boîte intérieure (x0, y0, x1, y1) et rayon ; frameOn = 0 sans cadre.
    property vector4d frameBox: Qt.vector4d(0, 0, 0, 0)
    property vector4d frameInfo: Qt.vector4d(0, 0, 0, 0)
    // Par forme : box, radii (haut-gauche, haut-droit, bas-droit, bas-gauche), slab (bande d'appui), params
    // (rayon du raccord, raccord avec : 0 rien / 1 slab / 2 cadre, activée, 0).
    property vector4d box0; property vector4d radii0; property vector4d slab0; property vector4d params0
    property vector4d box1; property vector4d radii1; property vector4d slab1; property vector4d params1
    property vector4d box2; property vector4d radii2; property vector4d slab2; property vector4d params2
    property vector4d box3; property vector4d radii3; property vector4d slab3; property vector4d params3
    property vector4d box4; property vector4d radii4; property vector4d slab4; property vector4d params4
    property vector4d box5; property vector4d radii5; property vector4d slab5; property vector4d params5

    fragmentShader: Qt.resolvedUrl("../shaders/glass.frag.qsb")

    Image {
        id: backdrop
        visible: false
        smooth: true
        source: fx.info?.url ?? ""
    }
}
