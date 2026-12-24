pragma Singleton
import QtQuick

QtObject {
    property date date: new Date()
    // Les consommateurs n'affichent que hh:mm / dd MMM : on se réveille une fois par minute, à la minute pile, au lieu de chaque seconde.
    function untilNextMinute() {
        var n = new Date();
        return 60050 - (n.getSeconds() * 1000 + n.getMilliseconds());
    }
    property Timer ticker: Timer {
        interval: Time.untilNextMinute()
        running: true
        repeat: true
        onTriggered: {
            Time.date = new Date();
            interval = Time.untilNextMinute();
        }
    }
    // Après un saut de l'horloge de Windows : relit l'heure et recale le réveil à la minute.
    function refresh() {
        date = new Date();
        ticker.interval = untilNextMinute();
        ticker.restart();
    }
    // Noms de jours et de mois dans la langue choisie (pas celle de Windows) ; l'anglais place le mois avant le jour.
    function formatDate(value, pattern) {
        const lang = Bridge.language || "en";
        const ordered = lang.startsWith("en") ? pattern.replace(/\b(d{1,2}) (M{3,4})\b/, "$2 $1") : pattern;
        return value.toLocaleString(Qt.locale(lang), ordered);
    }
    function format(pattern) {
        return formatDate(date, pattern);
    }
}
