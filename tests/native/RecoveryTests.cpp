// Essais à blanc des outils de secours : bureau, Explorateur et barre simulés. Usage : RecoveryTests.exe <scénario>
#include "../../src/backend/SecoursCore.h"
#include "../../src/backend/TaskbarRescueCore.h"
#include "../../src/backend/FolderRescueCore.h"
#include <cstdio>
#include <stdexcept>
#include <string>

static int fail(const char* why) {
    std::printf("FAIL %s\n", why);
    return 1;
}

static std::wstring wide_arg(const char* text) {
    wchar_t buffer[1024]{};
    MultiByteToWideChar(CP_ACP, 0, text, -1, buffer, 1023);
    return buffer;
}

int main(int argc, char** argv) {
    const std::string scenario = argc > 1 ? argv[1] : "";
    int calls = 0, waits = 0, dummy = 0;
    std::string order;
    // folders <racine Classes d'essai> <sauvegarde> <exe> : jamais les vraies clés.
    if (scenario == "folders" && argc == 5) {
        const std::wstring root = wide_arg(argv[2]);
        if (root.rfind(L"Software\\WinlestiaTest\\", 0) != 0) return fail("racine refusee");
        return restore_folders(HKEY_CURRENT_USER, root, wide_arg(argv[3]), {wide_arg(argv[4])}) ? 0 : fail("restauration");
    }
    auto wait = [&] { ++waits; };
    auto stop = [&] { order += "stop,"; };
    auto bar = [&] { order += "bar,"; };
    auto areas = [&] { order += "areas,"; };
    if (scenario == "no-shell-window") {
        // FindWindowSW sans fenêtre de bureau enregistrée : S_FALSE et aucun objet.
        HRESULT result = acquire_object([&](void** out) { ++calls; *out = nullptr; return S_FALSE; }, wait, 5);
        if (SUCCEEDED(result)) return fail("S_FALSE sans objet accepte");
        if (calls != 5 || waits != 4) return fail("nombre de tentatives");
    } else if (scenario == "shell-window-late") {
        HRESULT result = acquire_object([&](void** out) { *out = ++calls < 3 ? nullptr : &dummy; return calls < 3 ? S_FALSE : S_OK; }, wait, 5);
        if (result != S_OK || calls != 3) return fail("nouvelle tentative");
    } else if (scenario == "empty-desktop") {
        try {
            run_rescue(true, stop, bar, areas, [&] { order += "icons,"; throw std::runtime_error("aucune icone"); });
            return fail("echec des icones masque");
        } catch (const std::runtime_error&) {
        }
        if (order != "stop,bar,areas,icons,") return fail(order.c_str());
    } else if (scenario == "failing-steps") {
        run_rescue(true, [&] { order += "stop,"; throw std::runtime_error("x"); }, [&] { order += "bar,"; throw std::runtime_error("x"); }, areas,
                   [&] { order += "icons,"; });
        if (order != "stop,bar,areas,icons,") return fail(order.c_str());
    } else if (scenario == "arrange-only") {
        run_rescue(false, stop, bar, areas, [&] { order += "icons,"; });
        if (order != "areas,icons,") return fail(order.c_str());
    } else if (scenario == "kill-waits") {
        bool dead = false;
        std::string waited;
        const bool stopped = stop_process([&](DWORD ms) { waited += std::to_string(ms) + ",";
                                                         return dead ? WAIT_OBJECT_0 : WAIT_TIMEOUT; },
                                          [&] { dead = true; });
        if (!stopped || waited != "1000,2000,") return fail(waited.c_str());
    } else if (scenario == "kill-timeout") {
        if (stop_process([](DWORD) { return WAIT_TIMEOUT; }, [] {})) return fail("processus encore vivant annonce arrete");
    } else if (scenario == "guard-frame-only") {
        auto shown = plan_restore(true, false, true), hidden = plan_restore(true, false, false);
        if (shown.taskbar || hidden.taskbar) return fail("barre modifiee en mode cadre seul");
        if (shown.work_areas || !hidden.work_areas) return fail("zone de travail");
    } else if (scenario == "guard-taskbar") {
        auto replaced = plan_restore(true, true, false), manual = plan_restore(false, false, true);
        if (!replaced.taskbar || !replaced.work_areas || !manual.taskbar || !manual.work_areas) return fail("barre non rendue");
    } else if (scenario == "bar-title") {
        if (!is_winlestia_bar(L"Winlestia \u2014 barre des t\u00e2ches")) return fail("titre actuel non reconnu");
        if (is_winlestia_bar(L"Bloc-notes")) return fail("titre etranger reconnu");
    } else if (scenario == "bar-state") {
        if (saved_bar_state("{\"State\":1}", 2) != 1 || saved_bar_state("", 2) != 2) return fail("etat");
    } else if (scenario == "relaunch-crash") {
        if (!wants_relaunch({true, false, false, false, false, 0xC0000005ul}) || !wants_relaunch({true, false, false, false, false, 0xE0434352ul}))
            return fail("plantage non relance");
    } else if (scenario == "relaunch-refused") {
        const ParentEnd refused[] = {{false, false, false, false, false, 0xC0000005ul}, {true, true, false, false, false, 0xC0000005ul},
                                     {true, false, true, false, false, 0xC0000005ul},  {true, false, false, true, false, 0xC0000005ul},
                                     {true, false, false, false, true, 0xC0000005ul},  {true, false, false, false, false, 0},
                                     {true, false, false, false, false, 1},            {true, false, false, false, false, 0xFFFFFFFFul}};
        for (const auto& end : refused)
            if (wants_relaunch(end)) return fail("relance non voulue");
    } else if (scenario == "relaunch-count") {
        std::string history, updated;
        for (long long now = 1000; now < 1003; ++now) {
            if (!record_relaunch(history, now, updated)) return fail("relance refusee trop tot");
            history = updated;
        }
        if (record_relaunch(history, 1500, updated)) return fail("quatrieme relance");
        if (!record_relaunch(updated, 1600, updated)) return fail("fenetre de 10 minutes");
        if (!record_relaunch("abime\n99999\n", 1000, updated) || updated != "1000\n") return fail(updated.c_str());
    } else if (scenario == "session-end") {
        int slept = 0, closing = 2;
        const auto sleep = [&](int ms) { slept += ms; };
        const auto shutting = [&] { return closing-- > 0; };
        ParentEnd end{true, false, false, false, false, session_end_exit};
        wait_after_session_end(end, sleep, shutting);
        if (slept != 32000 || !wants_relaunch(end)) return fail("fin de session annulee : relance apres attente");
        slept = 0;
        end.exit_code = 0;
        wait_after_session_end(end, sleep, shutting);
        if (slept) return fail("sortie normale retardee");
    } else if (scenario == "explorer-wait") {
        int waited = 0;
        const auto sleep = [&](int) { ++waited; };
        if (!wait_for_explorer([&] { return waited == 3; }, [] { return false; }, sleep, 10)) return fail("Explorer revenu");
        if (wait_for_explorer([] { return false; }, [] { return false; }, sleep, 5)) return fail("attente non bornee");
        waited = 0;
        if (wait_for_explorer([] { return false; }, [] { return true; }, sleep, 5) || waited) return fail("moteur revenu");
    } else if (scenario == "icons") {
        if (!restores_icons(true, true, false) || !restores_icons(true, false, false)) return fail("icones non rendues");
        if (restores_icons(false, true, false) || restores_icons(true, true, true) || restores_icons(false, false, false))
            return fail("icones touchees a tort");
    } else {
        return fail("scenario inconnu");
    }
    std::printf("OK\n");
    return 0;
}
