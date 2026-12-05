import QtQuick

// Saisie réelle du texte (clavier, AltGr, touches mortes, IME, collage gérés par Qt) posée exactement sur l'objet texte de l'éditeur.
Item {
    id: root

    required property var canvas
    signal finished

    visible: canvas.editing
    x: canvas.editGeom.x
    y: canvas.editGeom.y
    width: canvas.editGeom.width
    height: canvas.editGeom.height

    Rectangle {
        anchors.fill: parent
        color: canvas.editBg
    }
    TextEdit {
        id: edit
        objectName: "captureTextEdit"
        x: canvas.editPad
        y: canvas.editPad
        width: parent.width - 2 * canvas.editPad
        height: parent.height - 2 * canvas.editPad
        color: canvas.editColor
        selectionColor: Qt.alpha(canvas.editColor, 0.35)
        selectedTextColor: canvas.editColor
        font.family: canvas.editFont
        font.pixelSize: canvas.editSize
        wrapMode: TextEdit.NoWrap
        textFormat: TextEdit.PlainText
        onTextChanged: if (canvas.editing && text !== canvas.editText) canvas.setEditText(text)
        Keys.onPressed: event => {
            const ctrl = event.modifiers & Qt.ControlModifier;
            if (event.key === Qt.Key_Escape || (ctrl && (event.key === Qt.Key_Return || event.key === Qt.Key_Enter))) {
                canvas.finishText();
                root.finished();
                event.accepted = true;
            }
        }
    }
    Connections {
        target: canvas
        function onEditingChanged() {
            if (canvas.editing) {
                edit.text = canvas.editText;
                edit.forceActiveFocus();
                edit.cursorPosition = edit.length;
            } else
                root.finished();
        }
    }
}
