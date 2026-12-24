// Règles partagées par RETABLIR_BARRE_WINDOWS.exe et SECOURS_BUREAU.exe : aucun appel système.
#pragma once
#include <string>
#include <vector>

inline bool is_winlestia_bar(const std::wstring& title) { return title == L"Winlestia \u2014 barre des t\u00e2ches"; }

struct RestorePlan {
    bool taskbar, work_areas;
};
// Gardien (`watch`) : la barre n'est rendue que si le témoin montre que nous l'avons modifiée (le cadre seul ne la touche jamais), et la
// zone de travail n'est pas remise à plein écran sous une barre Windows affichée. Lancé à la main, l'outil rend tout.
inline RestorePlan plan_restore(bool watch, bool marker, bool tray_shown) {
    const bool taskbar = !watch || marker;
    return {taskbar, taskbar || !tray_shown};
}

// Relance après plantage : seulement pour une mort du moteur que personne n'a voulue.
struct ParentEnd {
    bool watch, released, shutting_down, stop_marker, instance_running;
    unsigned long exit_code;
};
// 0 : sortie normale ; 1 : « Fin de tâche », taskkill /F, échec de démarrage déjà affiché ; 0xFFFFFFFF : Stop-Process -Force.
inline bool wants_relaunch(const ParentEnd& end) {
    return end.watch && !end.released && !end.shutting_down && !end.stop_marker && !end.instance_running && end.exit_code != 0 &&
           end.exit_code != 1 && end.exit_code != 0xFFFFFFFFul;
}

// Compteur sur disque (une date en secondes par ligne) : 3 relances au plus en 10 minutes. `updated` reçoit l'historique à réécrire.
inline bool record_relaunch(const std::string& history, long long now, std::string& updated) {
    std::vector<long long> recent;
    size_t start = 0;
    while (start < history.size()) {
        size_t end = history.find('\n', start);
        if (end == std::string::npos) end = history.size();
        long long at = 0;
        bool digits = false;
        for (size_t i = start; i < end && history[i] >= '0' && history[i] <= '9' && at < 100000000000LL; ++i) {
            at = at * 10 + (history[i] - '0');
            digits = true;
        }
        if (digits && at <= now && now - at < 600) recent.push_back(at);
        start = end + 1;
    }
    const bool allowed = recent.size() < 3;
    if (allowed) recent.push_back(now);
    updated.clear();
    for (long long at : recent) updated += std::to_string(at) + "\n";
    return allowed;
}

// Code de sortie du moteur fermé par une fin de session (Program.SessionEndExit). Une autre application peut l'annuler : on
// attend, et tant que Windows ferme encore la session. Une vraie fermeture tue le gardien pendant l'attente.
constexpr unsigned long session_end_exit = 3;
template <class Sleep, class Closing>
void wait_after_session_end(const ParentEnd& end, Sleep sleep, Closing closing) {
    if (!end.watch || end.released || end.exit_code != session_end_exit) return;
    sleep(30000);
    while (closing()) sleep(1000);
}

// Explorer absent : ni la barre ni les icônes ne peuvent être rendues. On l'attend (borné), sauf si un moteur reprend la main.
template <class Ready, class Abandon, class Sleep>
bool wait_for_explorer(Ready ready, Abandon abandon, Sleep sleep, int seconds) {
    for (int waited = 0; !ready(); ++waited) {
        if (waited >= seconds || abandon()) return false;
        sleep(1000);
    }
    return true;
}

// Icônes du Bureau : seulement si Winlestia les a cachées (témoin), après la mort du moteur ou à la main, moteur figé compris.
inline bool restores_icons(bool icons_marker, bool watch, bool released) {
    return icons_marker && (!watch || !released);
}

inline int saved_bar_state(const std::string& json, int fallback) {
    auto key = json.find("\"State\"");
    if (key == std::string::npos) key = json.find("\"state\"");
    if (key == std::string::npos) return fallback;
    auto digit = json.find_first_of("0123", json.find(':', key));
    return digit == std::string::npos ? fallback : json[digit] - '0';
}
