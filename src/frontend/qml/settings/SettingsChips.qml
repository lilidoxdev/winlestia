import QtQuick
import QtQuick.Layouts
import qs.components
import qs.services
import qs.config
import "."

// Rangée de pastilles prédéfinies ; la sélectionnée est remplie de la couleur d'accent. Gauche/Droite changent le choix, Entrée/Espace
// valident.
Flow {
    id: chips

    // [{label, value, objectName?}]
    property var model: []
    // Une valeur, ou un tableau de valeurs quand plusieurs pastilles peuvent être cochées.
    property var current
    property string namePrefix

    signal chosen(var value)

    spacing: Appearance.spacing.small

    Repeater {
        model: chips.model

        StyledRect {
            id: chip

            required property var modelData
            required property int index
            readonly property bool selected: Array.isArray(chips.current) ? chips.current.includes(modelData.value)
                : chips.current === modelData.value

            objectName: chips.namePrefix + modelData.value
            implicitWidth: label.implicitWidth + Appearance.padding.large * 2 + (selected ? checkIcon.width + Appearance.spacing.small : 0)
            implicitHeight: 34
            radius: Appearance.rounding.full
            color: selected ? Colours.palette.m3primary : Qt.alpha(Colours.palette.m3secondaryContainer, 1)
            activeFocusOnTab: true

            Behavior on implicitWidth {
                enabled: !Appearance.reducedEffects

                Anim {
                    duration: Appearance.anim.durations.small
                }
            }

            Keys.onPressed: event => {
                if (event.key === Qt.Key_Return || event.key === Qt.Key_Enter || event.key === Qt.Key_Space) {
                    chips.chosen(modelData.value);
                    event.accepted = true;
                } else if (Array.isArray(chips.current)) {
                    return;
                } else if (event.key === Qt.Key_Right && index < chips.model.length - 1) {
                    chips.chosen(chips.model[index + 1].value);
                    event.accepted = true;
                } else if (event.key === Qt.Key_Left && index > 0) {
                    chips.chosen(chips.model[index - 1].value);
                    event.accepted = true;
                }
            }

            StateLayer {
                color: chip.selected ? Colours.palette.m3onPrimary : Colours.palette.m3onSecondaryContainer

                function onClicked(): void {
                    chip.forceActiveFocus();
                    chips.chosen(chip.modelData.value);
                }
            }

            SettingsFocusRing {
                target: chip
            }

            Row {
                anchors.centerIn: parent
                spacing: Appearance.spacing.small

                MaterialIcon {
                    id: checkIcon

                    visible: chip.selected
                    anchors.verticalCenter: parent.verticalCenter
                    text: "check"
                    font.pointSize: Appearance.font.size.normal
                    color: Colours.palette.m3onPrimary
                }

                StyledText {
                    id: label

                    anchors.verticalCenter: parent.verticalCenter
                    text: chip.modelData.label
                    font.pointSize: Appearance.font.size.small
                    color: chip.selected ? Colours.palette.m3onPrimary : Colours.palette.m3onSecondaryContainer
                }
            }
        }
    }
}
