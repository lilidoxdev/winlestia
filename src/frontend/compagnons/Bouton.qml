import QtQuick

// Bouton blanc d'une bulle ; son texte prend la couleur du robot.
Rectangle {
    id: bouton
    property string texte
    property color encre
    signal clic
    width: libelle.implicitWidth + 32
    height: 36
    radius: 18
    color: "white"
    opacity: souris.pressed ? 0.75 : souris.containsMouse ? 0.9 : 1
    Accessible.role: Accessible.Button
    Accessible.name: texte
    Accessible.onPressAction: clic()
    Text {
        id: libelle
        anchors.centerIn: parent
        text: bouton.texte
        color: bouton.encre
        font { family: "Rubik"; pixelSize: 14; weight: Font.Medium; wordSpacing: 2 }
    }
    MouseArea { id: souris; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: bouton.clic() }
}
