// language: C++17, file: TaskbarRescue.cpp, target: Windows 11 x64 / MSVC, récupération indépendante de la barre des tâches
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <fstream>
#include <string>
#include "TaskbarRescueCore.h"

// Rend à chaque moniteur sa zone de travail complète (une réduction laissée par Winlestia ne survit pas au secours).
static BOOL CALLBACK reset_monitor(HMONITOR monitor, HDC, LPRECT, LPARAM) {
    MONITORINFO info{};
    info.cbSize = sizeof(info);
    if (GetMonitorInfoW(monitor, &info) && !EqualRect(&info.rcWork, &info.rcMonitor)) {
        RECT full = info.rcMonitor;
        SystemParametersInfoW(SPI_SETWORKAREA, 0, &full, SPIF_SENDCHANGE);
    }
    return TRUE;
}
static void reset_work_areas() { EnumDisplayMonitors(nullptr, nullptr, reset_monitor, 0); }

static BOOL CALLBACK show_bar(HWND window, LPARAM interactive) {
    wchar_t name[128]{};
    GetClassNameW(window, name, 128);
    if (wcscmp(name, L"Shell_TrayWnd") == 0 || wcscmp(name, L"Shell_SecondaryTrayWnd") == 0)
        ShowWindow(window, SW_SHOWNA);
    if (interactive) {
        wchar_t title[128]{};
        GetWindowTextW(window, title, 128);
        if (is_winlestia_bar(title)) {
            APPBARDATA custom{};
            custom.cbSize = sizeof(custom);
            custom.hWnd = window;
            SHAppBarMessage(ABM_REMOVE, &custom);
            ShowWindowAsync(window, SW_HIDE);
        }
    }
    return TRUE;
}

// Fenêtres d'autres applications rognées par un Winlestia mort : la logique (identité, position) vit dans le backend.
static void restore_windows(const std::wstring& folder) {
    const std::wstring backend = folder + L"Winlestia.exe";
    if (GetFileAttributesW((folder + L"modified-windows.json").c_str()) == INVALID_FILE_ATTRIBUTES ||
        GetFileAttributesW(backend.c_str()) == INVALID_FILE_ATTRIBUTES)
        return;
    std::wstring command = L"\"" + backend + L"\" --restore-windows";
    STARTUPINFOW startup{sizeof(startup)};
    PROCESS_INFORMATION process{};
    if (CreateProcessW(nullptr, command.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &startup, &process)) {
        WaitForSingleObject(process.hProcess, 5000);
        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
    }
}

// Même dossier que Store.DataDir (marqueurs et compteur de relances).
static std::wstring data_folder() {
    wchar_t buffer[MAX_PATH]{};
    const DWORD length = GetEnvironmentVariableW(L"WINLESTIA_DATA_DIR", buffer, MAX_PATH);
    if (length > 0 && length < MAX_PATH) return std::wstring(buffer) + L"\\";
    if (FAILED(SHGetFolderPathW(nullptr, CSIDL_LOCAL_APPDATA, nullptr, SHGFP_TYPE_CURRENT, buffer))) return L"";
    return std::wstring(buffer) + L"\\Panneaux\\";
}
static bool exists(const std::wstring& path) { return GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES; }

static bool instance_running() {
    HANDLE mutex = OpenMutexW(SYNCHRONIZE, FALSE, L"Local\\PanneauxGlassV5");
    if (mutex) CloseHandle(mutex);
    return mutex != nullptr;
}

// Exécutable voisin du gardien, jeton et droits hérités : aucun chemin n'est lu dans un fichier.
static bool start_neighbour(const std::wstring& folder, const wchar_t* name, const wchar_t* arguments, DWORD wait_ms) {
    const std::wstring executable = folder + name;
    if (!exists(executable)) return false;
    std::wstring command = L"\"" + executable + L"\" " + arguments;
    STARTUPINFOW startup{sizeof(startup)};
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(executable.c_str(), command.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, folder.c_str(),
                        &startup, &process))
        return false;
    DWORD code = 0;
    const bool done = !wait_ms || (WaitForSingleObject(process.hProcess, wait_ms) == WAIT_OBJECT_0 &&
                                   GetExitCodeProcess(process.hProcess, &code) && code == 0);
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return done;
}

// Le compteur doit être écrit avant de relancer : sans écriture possible, pas de relance (jamais de boucle sans fin).
static void relaunch(const std::wstring& folder, const std::wstring& data) {
    FILETIME time{};
    GetSystemTimeAsFileTime(&time);
    const long long now = static_cast<long long>(
        ((static_cast<unsigned long long>(time.dwHighDateTime) << 32) | time.dwLowDateTime) / 10000000ULL);
    const std::wstring path = data + L"relances";
    std::string history, updated;
    {
        std::ifstream file(path, std::ios::binary);
        history.assign(std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>());
    }
    if (!record_relaunch(history, now, updated)) return;
    std::ofstream file(path, std::ios::binary | std::ios::trunc);
    file << updated;
    file.close();
    if (!file) return;
    if (!start_neighbour(folder, L"Winlestia.exe", L"--qt-shell", 0))
        start_neighbour(folder, L"Panneaux.Glass.exe", L"--qt-shell", 0);
}

static bool tray_shown() {
    HWND tray = FindWindowW(L"Shell_TrayWnd", nullptr);
    RECT bar{}, visible{};
    MONITORINFO info{};
    info.cbSize = sizeof(info);
    if (!tray || !IsWindowVisible(tray) || !GetWindowRect(tray, &bar) ||
        !GetMonitorInfoW(MonitorFromWindow(tray, MONITOR_DEFAULTTONEAREST), &info) || !IntersectRect(&visible, &bar, &info.rcMonitor))
        return false;
    return visible.right - visible.left > 8 && visible.bottom - visible.top > 8;
}

int WINAPI wWinMain(HINSTANCE,HINSTANCE,PWSTR,int) {
    {
        using SetCtx = BOOL(WINAPI*)(DPI_AWARENESS_CONTEXT);
        auto set = reinterpret_cast<SetCtx>(GetProcAddress(GetModuleHandleW(L"user32.dll"), "SetProcessDpiAwarenessContext"));
        if (!set || !set(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2)) SetProcessDPIAware();
    }
    int count = 0;
    auto args = CommandLineToArgvW(GetCommandLineW(), &count);
    const bool watch = count == 5 && wcscmp(args[1], L"--watch-parent") == 0;
    ParentEnd end{watch, false, false, false, false, 0};
    if (watch) {
        HANDLE parent = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, wcstoul(args[2], nullptr, 10));
        HANDLE ready = OpenEventW(EVENT_MODIFY_STATE, FALSE, args[3]);
        HANDLE release = OpenEventW(SYNCHRONIZE, FALSE, args[4]);
        if (!parent || !ready || !release) {
            if (parent) CloseHandle(parent);
            if (ready) CloseHandle(ready);
            if (release) CloseHandle(release);
            LocalFree(args);
            return 2;
        }
        SetEvent(ready);
        HANDLE signals[]{parent, release};
        WaitForMultipleObjects(2, signals, FALSE, INFINITE);
        end.released = WaitForSingleObject(release, 0) == WAIT_OBJECT_0;
        if (!end.released && !GetExitCodeProcess(parent, &end.exit_code)) end.exit_code = 0;
        CloseHandle(parent);
        CloseHandle(ready);
        CloseHandle(release);
    } else if (HANDLE signal = OpenEventW(EVENT_MODIFY_STATE, FALSE, L"Local\\PanneauxGlassTaskbarRestore")) {
        SetEvent(signal);
        CloseHandle(signal);
    }
    if (args) LocalFree(args);
    wchar_t path[MAX_PATH]{};
    GetModuleFileNameW(nullptr, path, MAX_PATH);
    std::wstring folder(path);
    folder.resize(folder.find_last_of(L"\\/") + 1);
    if (watch && !end.released) {
        const std::wstring hidden = data_folder() + L"icones-masquees";
        const auto ready = [] { return FindWindowW(L"Shell_TrayWnd", nullptr) != nullptr && GetShellWindow() != nullptr; };
        if (!ready() && (exists(hidden) || exists(folder + L"taskbar-session.json.pending"))) {
            if (wait_for_explorer(ready, [] { return instance_running() || GetSystemMetrics(SM_SHUTTINGDOWN) != 0; },
                                  [](int ms) { Sleep(ms); }, 600))
                Sleep(3000);   // la vue du Bureau se publie après la barre
            if (instance_running()) return 0;   // relancé pendant l'attente : son propre gardien prend la suite
        }
    }
    std::ifstream file(folder + L"taskbar-session.json", std::ios::binary);
    const std::string json((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
    const int state = saved_bar_state(json, ABS_ALWAYSONTOP);
    const bool marker = GetFileAttributesW((folder + L"taskbar-session.json.pending").c_str()) != INVALID_FILE_ATTRIBUTES;
    const RestorePlan plan = plan_restore(watch, marker, tray_shown());
    if (plan.work_areas) reset_work_areas();
    if (plan.taskbar) {
        APPBARDATA bar{};
        bar.cbSize = sizeof(bar);
        bar.hWnd = FindWindowW(L"Shell_TrayWnd", nullptr);
        bar.lParam = state;
        SHAppBarMessage(ABM_SETSTATE, &bar);
        EnumWindows(show_bar, watch ? 0 : 1);
        // Réglage d'origine rendu : le prochain démarrage peut relire celui de Windows.
        if (bar.hWnd) DeleteFileW((folder + L"taskbar-session.json.pending").c_str());
    }
    const std::wstring data = data_folder();
    const std::wstring icons = data + L"icones-masquees";
    if (!data.empty() && restores_icons(exists(icons), watch, end.released) &&
        start_neighbour(folder, L"SECOURS_BUREAU.exe", L"--show-only --silent", 8000))
        DeleteFileW(icons.c_str());
    restore_windows(folder);
    wait_after_session_end(end, [](int ms) { Sleep(ms); }, [] { return GetSystemMetrics(SM_SHUTTINGDOWN) != 0; });
    // Barre, icônes et fenêtres sont rendues : la relance ne vient qu'ensuite.
    end.shutting_down = GetSystemMetrics(SM_SHUTTINGDOWN) != 0;
    end.stop_marker = data.empty() || exists(data + L"arret-voulu");
    end.instance_running = instance_running();
    if (wants_relaunch(end)) relaunch(folder, data);
    return 0;
}
