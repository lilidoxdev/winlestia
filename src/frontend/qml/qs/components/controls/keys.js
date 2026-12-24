.pragma library

// Entrée et Espace activent une fois ; les répétitions automatiques sont absorbées.
function activate(event, action) {
    if (event.key !== Qt.Key_Space && event.key !== Qt.Key_Return && event.key !== Qt.Key_Enter)
        return;
    event.accepted = true;
    if (!event.isAutoRepeat)
        action();
}

// Flèches, Origine, Fin et pages d'un curseur. « pressed » encadre le geste comme à la souris.
function slide(slider, event) {
    const span = slider.to - slider.from;
    const step = slider.stepSize > 0 ? slider.stepSize : span / 20;
    const page = Math.max(step, span / 10);
    let value = slider.value;
    switch (event.key) {
    case Qt.Key_Left:
    case Qt.Key_Down:
        value -= step;
        break;
    case Qt.Key_Right:
    case Qt.Key_Up:
        value += step;
        break;
    case Qt.Key_PageDown:
        value -= page;
        break;
    case Qt.Key_PageUp:
        value += page;
        break;
    case Qt.Key_Home:
        value = slider.from;
        break;
    case Qt.Key_End:
        value = slider.to;
        break;
    default:
        return;
    }
    event.accepted = true;
    value = Math.max(Math.min(slider.from, slider.to), Math.min(Math.max(slider.from, slider.to), value));
    if (value === slider.value)
        return;
    slider.pressed = true;
    slider.value = value;
    slider.moved();
}

function release(slider, event) {
    if (!event.isAutoRepeat && slider.pressed)
        slider.pressed = false;
}
