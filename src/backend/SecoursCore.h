// Logique du secours sans effet sur le bureau : testée par tests/native/RecoveryTests.cpp.
#pragma once
#include <windows.h>

// Un objet COM n'est obtenu que sur S_OK avec un pointeur non nul : sans fenêtre de bureau enregistrée, FindWindowSW répond
// S_FALSE et rien. Quelques tentatives espacées couvrent un Explorateur qui redémarre.
template <class Fetch, class Wait> HRESULT acquire_object(Fetch fetch, Wait wait, int attempts) {
    HRESULT result = E_FAIL;
    for (int attempt = 0; attempt < attempts; ++attempt) {
        if (attempt > 0) wait();
        void* object = nullptr;
        result = fetch(&object);
        if (result == S_OK && object) return S_OK;
        if (SUCCEEDED(result)) result = E_POINTER;
    }
    return result;
}

// Fin demandée puis forcée. TerminateProcess est asynchrone : on attend la fin réelle (bornée), sinon le processus passe pour vivant
// aux yeux du secours des fenêtres. Faux = toujours vivant.
template <class Wait, class Kill> bool stop_process(Wait wait, Kill terminate) {
    if (wait(1000) == WAIT_OBJECT_0) return true;
    terminate();
    return wait(2000) == WAIT_OBJECT_0;
}

// Ordre du secours : arrêter Winlestia, rendre la barre puis la zone de travail, et seulement ensuite les icônes. Une étape en échec
// ne bloque pas les suivantes ; l'échec des icônes (dernière étape) remonte à l'appelant pour être signalé.
template <class Stop, class Bar, class Areas, class Icons> void run_rescue(bool stop, Stop stop_shell, Bar restore_bar, Areas reset_areas, Icons icons) {
    auto attempt = [](auto& step) {
        try {
            step();
        } catch (...) {
        }
    };
    if (stop) {
        attempt(stop_shell);
        attempt(restore_bar);
    }
    attempt(reset_areas);
    icons();
}
