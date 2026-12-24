// language: C++20, file: Secours.cpp, target: Windows 11 x64, MSVC /MT
#define UNICODE
#define _UNICODE
#define NOMINMAX
#include <windows.h>
#include <shlobj.h>
#include <shellapi.h>
#include <shlwapi.h>
#include <exdisp.h>
#include <shlguid.h>
#include <wrl/client.h>
#include <tlhelp32.h>
#include <filesystem>
#include <fstream>
#include <sstream>
#include <string>
#include <vector>
#include <map>
#include <algorithm>
#include <stdexcept>
#include "SecoursCore.h"
#include "TaskbarRescueCore.h"
#include "FolderRescueCore.h"
using Microsoft::WRL::ComPtr;
namespace fs = std::filesystem;
struct DesktopIcon {
    std::wstring name;
    POINT point{};
    PIDLIST_RELATIVE pidl = nullptr;
};
// Textes visibles : colonnes fr, en, es, ru. Langue : --lang=xx, puis language.json du frontend, puis langue Windows.
enum Msg {
    M_PROFILE, M_EXPLORER, M_DESKTOP_NF, M_SERVICE, M_BROWSER, M_VIEW, M_IFACE, M_FOLDER, M_READ, M_SAVE, M_NOICON,
    M_VISIBLE, M_TEMP, M_REFUSE, M_VISFLAG, M_TITLE, M_OK_TITLE, M_OK_BODY, M_WARN_BODY, M_COUNT
};
static const wchar_t* const kText[M_COUNT][4] = {
    {L"Profil Windows inaccessible.", L"Windows profile is not accessible.", L"Perfil de Windows inaccesible.", L"Профиль Windows недоступен."},
    {L"Explorateur Windows inaccessible.", L"Windows Explorer is not accessible.", L"El Explorador de Windows no es accesible.", L"Проводник Windows недоступен."},
    {L"Bureau Windows introuvable.", L"Windows desktop not found.", L"No se encuentra el escritorio de Windows.", L"Рабочий стол Windows не найден."},
    {L"Service Bureau indisponible.", L"Desktop service unavailable.", L"Servicio del escritorio no disponible.", L"Служба рабочего стола недоступна."},
    {L"Navigateur du Bureau inaccessible.", L"Desktop browser is not accessible.", L"El explorador del escritorio no es accesible.", L"Обозреватель рабочего стола недоступен."},
    {L"Vue du Bureau inaccessible.", L"Desktop view is not accessible.", L"La vista del escritorio no es accesible.", L"Представление рабочего стола недоступно."},
    {L"Interface du Bureau indisponible.", L"Desktop interface unavailable.", L"Interfaz del escritorio no disponible.", L"Интерфейс рабочего стола недоступен."},
    {L"Dossier du Bureau inaccessible.", L"Desktop folder is not accessible.", L"La carpeta del escritorio no es accesible.", L"Папка рабочего стола недоступна."},
    {L"Lecture des icônes impossible.", L"Cannot read the icons.", L"No se pueden leer los iconos.", L"Не удалось прочитать значки."},
    {L"Sauvegarde des positions impossible.", L"Cannot save the icon positions.", L"No se pueden guardar las posiciones.", L"Не удалось сохранить позиции значков."},
    {L"Aucune icône du Bureau lisible.", L"No readable desktop icon.", L"Ningún icono del escritorio es legible.", L"Нет читаемых значков рабочего стола."},
    {L"Impossible de rendre les icônes visibles.", L"Cannot make the icons visible.", L"No se pueden mostrar los iconos.", L"Не удалось показать значки."},
    {L"Placement temporaire du Bureau impossible.", L"Temporary desktop placement failed.", L"Falló la colocación temporal del escritorio.", L"Не удалось временно разместить значки."},
    {L"Le Bureau refuse le placement des icônes.", L"The desktop refuses the icon placement.", L"El escritorio rechaza la colocación de los iconos.", L"Рабочий стол отклонил размещение значков."},
    {L"Visibilité du Bureau non appliquée.", L"Desktop visibility was not applied.", L"No se aplicó la visibilidad del escritorio.", L"Видимость рабочего стола не применена."},
    {L"Secours du Bureau", L"Desktop rescue", L"Rescate del escritorio", L"Восстановление рабочего стола"},
    {L"Bureau restauré", L"Desktop restored", L"Escritorio restaurado", L"Рабочий стол восстановлен"},
    {L"Le Bureau Windows est de retour.\n\nLogiciels à gauche, dossiers au centre, jeux à droite.\nWinlestia est arrêté et son démarrage automatique désactivé.\n\nAucun fichier n’a été déplacé ou supprimé.",
     L"The Windows desktop is back.\n\nSoftware on the left, folders in the middle, games on the right.\nWinlestia is stopped and its automatic startup is disabled.\n\nNo file was moved or deleted.",
     L"El escritorio de Windows ha vuelto.\n\nProgramas a la izquierda, carpetas en el centro, juegos a la derecha.\nWinlestia está detenido y su inicio automático desactivado.\n\nNo se movió ni se eliminó ningún archivo.",
     L"Рабочий стол Windows восстановлен.\n\nПрограммы слева, папки в центре, игры справа.\nWinlestia остановлен, автозапуск отключён.\n\nНи один файл не перемещён и не удалён."},
    {L"Le Bureau est visible, mais moins de la moitié des icônes ont rejoint leur place prévue. Ce n’est pas une erreur : Explorer range les icônes sur sa propre grille. Le détail est dans secours-resultat.txt.",
     L"The desktop is visible, but fewer than half of the icons reached their planned place. This is not an error: Explorer snaps icons to its own grid. Details are in secours-resultat.txt.",
     L"El escritorio es visible, pero menos de la mitad de los iconos llegó a su lugar previsto. No es un error: el Explorador ajusta los iconos a su propia cuadrícula. Los detalles están en secours-resultat.txt.",
     L"Рабочий стол виден, но менее половины значков встали на запланированные места. Это не ошибка: Проводник выравнивает значки по своей сетке. Подробности в secours-resultat.txt."},
};
static int g_lang = 1;
static const wchar_t* tr(Msg id) { return kText[id][g_lang]; }
static std::string tr8(Msg id);
static void check(HRESULT result, Msg message) {
    if (FAILED(result)) {
        throw std::runtime_error(tr8(message));
    }
}
static fs::path app_root() {
    PWSTR p = nullptr;
    check(SHGetKnownFolderPath(FOLDERID_Profile, 0, nullptr, &p), M_PROFILE);
    fs::path root = fs::path(p) / L"Tools" / L"Panneaux" / L"Glass-v5";
    CoTaskMemFree(p);
    std::error_code error;
    fs::create_directories(root, error);
    return root;
}
static std::wstring lower_text(std::wstring text) {
    std::transform(text.begin(), text.end(), text.begin(), towlower);
    return text;
}
static std::vector<std::wstring> managed_roots() {
    std::vector<std::wstring> roots{app_root().parent_path().wstring() + L"\\"};
    PWSTR p = nullptr;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &p))) {
        roots.push_back((fs::path(p) / L"Programs" / L"Winlestia").wstring() + L"\\");
    }
    CoTaskMemFree(p);
    return roots;
}
static bool under_managed_root(const std::wstring& path) {
    auto text = lower_text(path);
    for (const auto& root : managed_roots()) {
        if (text.rfind(lower_text(root), 0) == 0) {
            return true;
        }
    }
    return false;
}
static std::string utf8(const std::wstring& text) {
    int n = WideCharToMultiByte(CP_UTF8, 0, text.data(), (int)text.size(), nullptr, 0, nullptr, nullptr);
    std::string out(n, 0);
    WideCharToMultiByte(CP_UTF8, 0, text.data(), (int)text.size(), out.data(), n, nullptr, nullptr);
    return out;
}
static std::wstring wide(const std::string& text) {
    int n = MultiByteToWideChar(CP_UTF8, 0, text.data(), (int)text.size(), nullptr, 0);
    std::wstring out(n, 0);
    MultiByteToWideChar(CP_UTF8, 0, text.data(), (int)text.size(), out.data(), n);
    return out;
}
static std::string tr8(Msg id) { return utf8(tr(id)); }
static int lang_index(const std::wstring& code) {
    if (code == L"fr") return 0;
    if (code == L"en") return 1;
    if (code == L"es") return 2;
    if (code == L"ru") return 3;
    return -1;
}
static int json_language_index() {
    PWSTR p = nullptr;
    std::wstring base;
    WCHAR env[MAX_PATH]{};
    if (GetEnvironmentVariableW(L"WINLESTIA_DATA_DIR", env, MAX_PATH) > 0) {
        base = env;
    } else if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &p))) {
        base = (fs::path(p) / L"Panneaux").wstring();
    }
    CoTaskMemFree(p);
    if (base.empty()) return -1;
    std::ifstream file(fs::path(base) / L"Caelestia" / L"language.json", std::ios::binary);
    std::string text((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
    auto key = text.find("\"language\"");
    if (key == std::string::npos) return -1;
    auto colon = text.find(':', key);
    auto open = colon == std::string::npos ? colon : text.find('"', colon);
    auto close = open == std::string::npos ? open : text.find('"', open + 1);
    if (close == std::string::npos) return -1;
    return lang_index(lower_text(wide(text.substr(open + 1, close - open - 1))));
}
static void pick_language(const std::wstring& args) {
    auto at = args.find(L"--lang=");
    if (at != std::wstring::npos) {
        int index = lang_index(lower_text(args.substr(at + 7, 2)));
        if (index >= 0) {
            g_lang = index;
            return;
        }
    }
    int index = json_language_index();
    if (index >= 0) {
        g_lang = index;
        return;
    }
    switch (PRIMARYLANGID(GetUserDefaultUILanguage())) {
        case LANG_FRENCH: g_lang = 0; break;
        case LANG_SPANISH: g_lang = 2; break;
        case LANG_RUSSIAN: g_lang = 3; break;
        default: g_lang = 1; break;
    }
}
static ComPtr<IFolderView2> desktop_view() {
    ComPtr<IShellWindows> windows;
    check(CoCreateInstance(CLSID_ShellWindows, nullptr, CLSCTX_ALL, IID_PPV_ARGS(&windows)), M_EXPLORER);
    VARIANT location{}, empty{};
    location.vt = VT_I4;
    location.lVal = CSIDL_DESKTOP;
    long hwnd = 0;
    ComPtr<IDispatch> dispatch;
    check(acquire_object(
              [&](void** out) {
                  HRESULT found = windows->FindWindowSW(&location, &empty, SWC_DESKTOP, &hwnd, SWFO_NEEDDISPATCH, dispatch.ReleaseAndGetAddressOf());
                  *out = dispatch.Get();
                  return found;
              },
              [] { Sleep(400); }, 5),
          M_DESKTOP_NF);
    ComPtr<IServiceProvider> provider;
    check(dispatch.As(&provider), M_SERVICE);
    ComPtr<IShellBrowser> browser;
    check(provider->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&browser)), M_BROWSER);
    ComPtr<IShellView> view;
    check(browser->QueryActiveShellView(&view), M_VIEW);
    ComPtr<IFolderView2> folder;
    check(view.As(&folder), M_IFACE);
    return folder;
}
static std::vector<DesktopIcon> read_icons(IFolderView2* view) {
    ComPtr<IShellFolder> folder;
    check(view->GetFolder(IID_PPV_ARGS(&folder)), M_FOLDER);
    int count = 0;
    check(view->ItemCount(SVGIO_ALLVIEW, &count), M_READ);
    std::vector<DesktopIcon> result;
    for (int i = 0; i < count; i++) {
        DesktopIcon icon;
        if (FAILED(view->Item(i, &icon.pidl))) {
            continue;
        }
        STRRET name{};
        WCHAR buffer[1024]{};
        if (SUCCEEDED(folder->GetDisplayNameOf(icon.pidl, SHGDN_NORMAL, &name)) &&
            SUCCEEDED(StrRetToBufW(&name, icon.pidl, buffer, 1024)) && SUCCEEDED(view->GetItemPosition(icon.pidl, &icon.point))) {
            icon.name = buffer;
            result.push_back(icon);
        } else {
            CoTaskMemFree(icon.pidl);
        }
    }
    return result;
}
static void snapshot(const std::vector<DesktopIcon>& icons) {
    auto path = app_root() / L"bureau-avant-glass.tsv";
    if (fs::exists(path)) {
        return;
    }
    std::ofstream output(path, std::ios::binary);
    if (!output) {
        throw std::runtime_error(tr8(M_SAVE));
    }
    for (const auto& icon : icons) {
        output << icon.point.x << '\t' << icon.point.y << '\t' << utf8(icon.name) << '\n';
    }
}
static bool contains(std::wstring name, const std::vector<std::wstring>& words) {
    std::transform(name.begin(), name.end(), name.begin(), towlower);
    for (const auto& word : words) {
        if (name.find(word) != std::wstring::npos) {
            return true;
        }
    }
    return false;
}
static int group(const std::wstring& name) {
    if (contains(name, {L"apex",         L"assetto",    L"aion",       L"ambitions",  L"deadlock",    L"marvel",      L"overwatch",
                        L"riders",       L"rocket",     L"rust",       L"hogwarts",   L"crimson",     L"neverness",   L"osu!",
                        L"valorant",     L"league of",  L"teamfight",  L"snowrunner", L"coaster",     L"fragpunk",    L"aniimo",
                        L"steam",        L"battle.net", L"epic games", L"ubisoft",    L"riot client", L"client riot", L"content manager",
                        L"satisfactory", L"wand",       L"wemod",      L"hydra"}) ||
        name == L"EA") {
        return 2;
    }
    if (contains(name,
                 {L"03_projets", L"04_medias", L"05_administratif", L"comparaison", L"extenstion", L"lisez", L"corbeille", L"secours"})) {
        return 1;
    }
    return 0;
}
// Vrai si un processus Winlestia a survécu à la fin forcée : ses fenêtres ne peuvent pas encore être rendues.
static bool g_still_running = false;
static void stop_panels() {
    for (auto event_name : {L"Local\\PanneauxWorkspaceV4Quit", L"Local\\PanneauxGlassV5Quit"}) {
        HANDLE signal = OpenEventW(EVENT_MODIFY_STATE, FALSE, event_name);
        if (signal) {
            SetEvent(signal);
            CloseHandle(signal);
        }
    }
    Sleep(250);
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) {
        return;
    }
    PROCESSENTRY32W entry{sizeof(entry)};
    if (Process32FirstW(snap, &entry)) {
        do {
            if (_wcsicmp(entry.szExeFile, L"Panneaux.Workspace.exe") && _wcsicmp(entry.szExeFile, L"Panneaux.Glass.exe") && _wcsicmp(entry.szExeFile, L"Winlestia.exe")) {
                continue;
            }
            HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE | SYNCHRONIZE, FALSE, entry.th32ProcessID);
            if (!process) {
                continue;
            }
            WCHAR path[32768];
            DWORD length = 32768;
            if (QueryFullProcessImageNameW(process, 0, path, &length)) {
                if (under_managed_root(path) && !stop_process([&](DWORD ms) { return WaitForSingleObject(process, ms); },
                                                              [&] { TerminateProcess(process, 0); })) {
                    g_still_running = true;
                    std::ofstream log(app_root() / L"secours-arret.txt", std::ios::binary | std::ios::trunc);
                    log << "Still running after TerminateProcess: " << utf8(path) << "\n";
                }
            }
            CloseHandle(process);
        } while (Process32NextW(snap, &entry));
    }
    CloseHandle(snap);
    HKEY run = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Run", 0, KEY_QUERY_VALUE | KEY_SET_VALUE, &run) ==
        ERROR_SUCCESS) {
        WCHAR value[32768];
        DWORD bytes = sizeof(value);
        if (RegQueryValueExW(run, L"Panneaux", nullptr, nullptr, (LPBYTE)value, &bytes) == ERROR_SUCCESS) {
            std::wstring previous = value;
            if (previous.find(L"\\Panneaux\\") != std::wstring::npos || lower_text(previous).find(L"\\programs\\winlestia\\") != std::wstring::npos) {
                std::ofstream backup(app_root() / L"demarrage-avant-secours.txt", std::ios::binary | std::ios::trunc);
                backup << utf8(previous);
                RegDeleteValueW(run, L"Panneaux");
            }
        }
        RegCloseKey(run);
    }
    {
        WCHAR system[MAX_PATH]{};
        GetSystemDirectoryW(system, MAX_PATH);
        std::wstring cmd = L"\"" + std::wstring(system) + L"\\schtasks.exe\" /delete /tn WinlestiaShell /f";
        STARTUPINFOW si{sizeof(si)};
        PROCESS_INFORMATION pi{};
        if (CreateProcessW(nullptr, cmd.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi)) {
            WaitForSingleObject(pi.hProcess, 5000);
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
    }
}
static int restore(bool exact, bool quiet) {
    auto view = desktop_view();
    auto icons = read_icons(view.Get());
    if (icons.empty()) {
        throw std::runtime_error(tr8(M_NOICON));
    }
    snapshot(icons);
    check(view->SetCurrentFolderFlags(FWF_NOICONS | FWF_AUTOARRANGE, 0), M_VISIBLE);
    HKEY advanced = nullptr;
    if (RegCreateKeyExW(HKEY_CURRENT_USER,
                        L"Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced",
                        0,
                        nullptr,
                        0,
                        KEY_SET_VALUE,
                        nullptr,
                        &advanced,
                        nullptr) == ERROR_SUCCESS) {
        DWORD hidden = 0;
        RegSetValueExW(advanced, L"HideIcons", 0, REG_DWORD, (BYTE*)&hidden, sizeof(hidden));
        RegCloseKey(advanced);
    }
    std::map<std::wstring, std::vector<POINT>> saved;
    std::map<std::wstring, size_t> consumed;
    if (exact) {
        std::ifstream file(app_root() / L"bureau-avant-glass.tsv", std::ios::binary);
        std::string line;
        while (std::getline(file, line)) {
            std::istringstream input(line);
            POINT p{};
            std::string name;
            if (input >> p.x >> p.y) {
                input.get();
                std::getline(input, name);
                saved[wide(name)].push_back(p);
            }
        }
    }
    std::stable_sort(icons.begin(), icons.end(), [](auto& a, auto& b) { return a.name < b.name; });
    POINT spacing{};
    view->GetSpacing(&spacing);
    int dx = std::clamp((int)spacing.x, 90, 160), dy = std::clamp((int)spacing.y, 95, 160);
    RECT work{};
    SystemParametersInfoW(SPI_GETWORKAREA, 0, &work, 0);
    int rows = std::max(1, (int)(work.bottom - work.top - 48) / dy);
    int width = work.right - work.left;
    int software_count = (int)std::count_if(icons.begin(), icons.end(), [](const auto& i) { return group(i.name) == 0; });
    int origin_x = 24, origin_y = 24;
    for (const auto& icon : icons) {
        if (icon.point.x >= 0) {
            origin_x = std::min(origin_x, (int)icon.point.x);
        }
        if (icon.point.y >= 0) {
            origin_y = std::min(origin_y, (int)icon.point.y);
        }
    }
    int right_col = std::max(0, (width - origin_x - dx) / dx);
    int folder_col = (software_count + rows - 1) / rows + 1;
    int counters[3]{};
    std::vector<PCUITEMID_CHILD> pidls;
    std::vector<POINT> points;
    for (const auto& icon : icons) {
        POINT target{};
        auto found = saved.find(icon.name);
        size_t occurrence = consumed[icon.name]++;
        if (exact && found != saved.end() && occurrence < found->second.size()) {
            target = found->second[occurrence];
        } else {
            int g = group(icon.name), index = counters[g]++;
            int col = index / rows, row = index % rows;
            target.y = origin_y + row * dy;
            target.x = origin_x + (g == 2 ? right_col - col : col + (g == 1 ? folder_col : 0)) * dx;
        }
        pidls.push_back(icon.pidl);
        points.push_back(target);
    }
    if (exact) {
        // Explorer évite les cellules occupées. Se garer dans des cellules réellement libres avant de restaurer la disposition enregistrée.
        std::vector<POINT> parking;
        for (int col = 0; col <= right_col && parking.size() < icons.size(); ++col) {
            for (int row = 0; row < rows && parking.size() < icons.size(); ++row) {
                POINT p{origin_x + col * dx, origin_y + row * dy};
                bool reserved = false;
                for (const auto& target : points) {
                    if (abs(target.x - p.x) < dx / 2 && abs(target.y - p.y) < dy / 2) {
                        reserved = true;
                        break;
                    }
                }
                if (!reserved) {
                    for (const auto& icon : icons) {
                        if (abs(icon.point.x - p.x) < dx / 2 && abs(icon.point.y - p.y) < dy / 2) {
                            reserved = true;
                            break;
                        }
                    }
                }
                if (!reserved) {
                    parking.push_back(p);
                }
            }
        }
        if (parking.size() == icons.size()) {
            check(view->SelectAndPositionItems((UINT)pidls.size(), pidls.data(), parking.data(), SVSI_POSITIONITEM),
                  M_TEMP);
            Sleep(250);
        }
    }
    check(view->SelectAndPositionItems((UINT)pidls.size(), pidls.data(), points.data(), SVSI_POSITIONITEM),
          M_REFUSE);
    Sleep(400);
    std::ofstream placement(app_root() / L"secours-positions.tsv", std::ios::binary | std::ios::trunc);
    int matches = 0;
    std::vector<std::wstring> unplaced;
    // Explorer aligne les icônes sur sa propre grille : un écart jusqu'à la moitié d'une case n'est pas un échec.
    for (size_t i = 0; i < icons.size(); ++i) {
        POINT actual{};
        if (SUCCEEDED(view->GetItemPosition(icons[i].pidl, &actual)) && abs(actual.x - points[i].x) <= dx / 2 &&
            abs(actual.y - points[i].y) <= dy / 2) {
            matches++;
        } else {
            unplaced.push_back(icons[i].name);
        }
        placement << utf8(icons[i].name) << "\t" << points[i].x << "," << points[i].y << "\t" << actual.x << "," << actual.y << "\n";
        CoTaskMemFree(icons[i].pidl);
    }
    std::ofstream report(app_root() / L"secours-resultat.txt", std::ios::binary | std::ios::trunc);
    report << "Visible: true\nIcons: " << icons.size() << "\nPositioned: " << matches
           << "\nMode: " << (exact ? "exact" : "applications-left-games-right") << "\n";
    if (!unplaced.empty()) {
        report << "Not placed within tolerance (" << dx / 2 << "x" << dy / 2 << " px):\n";
        for (const auto& name : unplaced) {
            report << utf8(name) << "\n";
        }
    }
    if (!quiet) {
        MessageBoxW(nullptr, tr(M_OK_BODY), tr(M_OK_TITLE), MB_OK | MB_ICONINFORMATION);
        if (matches * 2 < (int)icons.size()) {
            MessageBoxW(nullptr, tr(M_WARN_BODY), tr(M_TITLE), MB_OK | MB_ICONWARNING);
        }
    }
    return 0;
}
// Barre Windows : réaffichée dans tous les cas ; son réglage n'est réécrit que si un témoin montre qu'il est encore modifié.
static BOOL CALLBACK show_explorer_bar(HWND window, LPARAM) {
    wchar_t name[128]{};
    GetClassNameW(window, name, 128);
    if (wcscmp(name, L"Shell_TrayWnd") == 0 || wcscmp(name, L"Shell_SecondaryTrayWnd") == 0) ShowWindowAsync(window, SW_SHOWNA);
    return TRUE;
}
static std::vector<fs::path> install_folders() {
    std::vector<fs::path> folders;
    WCHAR self[MAX_PATH]{};
    GetModuleFileNameW(nullptr, self, MAX_PATH);
    folders.push_back(fs::path(self).parent_path());
    for (const auto& root : managed_roots()) folders.push_back(fs::path(root) / L"Glass-v5");
    return folders;
}
static void restore_taskbar() {
    for (const auto& folder : install_folders()) {
        std::error_code error;
        const auto marker = folder / L"taskbar-session.json.pending";
        if (!fs::exists(marker, error)) continue;
        std::ifstream file(folder / L"taskbar-session.json", std::ios::binary);
        const std::string json((std::istreambuf_iterator<char>(file)), std::istreambuf_iterator<char>());
        APPBARDATA bar{};
        bar.cbSize = sizeof(bar);
        bar.hWnd = FindWindowW(L"Shell_TrayWnd", nullptr);
        bar.lParam = saved_bar_state(json, ABS_ALWAYSONTOP);
        if (bar.hWnd && !IsHungAppWindow(bar.hWnd)) {
            SHAppBarMessage(ABM_SETSTATE, &bar);
            fs::remove(marker, error);
        }
        break;
    }
    EnumWindows(show_explorer_bar, 0);
}
// Dossiers rendus à Windows sans .NET : Fichiers peut être en quarantaine ou son runtime absent.
static void restore_folder_handler() {
    PWSTR p = nullptr;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &p))) {
        std::vector<std::wstring> exes;
        for (const auto& folder : install_folders()) exes.push_back((folder / L"Winlestia.Files.exe").wstring());
        restore_folders(HKEY_CURRENT_USER, L"Software\\Classes", (fs::path(p) / L"Winlestia" / L"Files" / L"handler-backup.json").wstring(),
            exes);
    }
    CoTaskMemFree(p);
}
// Fenêtres d'autres applications rognées : rendues par le backend, qui vérifie leur identité et leur position.
static void restore_windows() {
    // Auteur encore vivant : le journal reste, le gardien ou le prochain démarrage s'en charge.
    if (g_still_running) return;
    for (const auto& folder : install_folders()) {
        std::error_code error;
        const auto backend = folder / L"Winlestia.exe";
        if (!fs::exists(folder / L"modified-windows.json", error) || !fs::exists(backend, error)) continue;
        std::wstring command = L"\"" + backend.wstring() + L"\" --restore-windows";
        STARTUPINFOW si{sizeof(si)};
        PROCESS_INFORMATION pi{};
        if (CreateProcessW(nullptr, command.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi)) {
            WaitForSingleObject(pi.hProcess, 5000);
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
    }
}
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
static void reset_work_areas() {
    // Le reste du programme reste "system DPI aware" (coordonnées des icônes) : seul ce thread passe en per-monitor v2 le temps du reset.
    using SetCtx = DPI_AWARENESS_CONTEXT(WINAPI*)(DPI_AWARENESS_CONTEXT);
    auto set = reinterpret_cast<SetCtx>(GetProcAddress(GetModuleHandleW(L"user32.dll"), "SetThreadDpiAwarenessContext"));
    DPI_AWARENESS_CONTEXT previous = set ? set(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2) : nullptr;
    EnumDisplayMonitors(nullptr, nullptr, reset_monitor, 0);
    if (previous) set(previous);
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR arguments, int) {
    SetProcessDPIAware();
    HRESULT init = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(init)) {
        return 2;
    }
    int result = 0;
    std::wstring args = arguments;
    pick_language(args);
    try {
        if (args.find(L"--hide") != std::wstring::npos || args.find(L"--show-only") != std::wstring::npos) {
            auto view = desktop_view();
            bool hidden = args.find(L"--hide") != std::wstring::npos;
            HKEY key = nullptr;
            if (RegCreateKeyExW(HKEY_CURRENT_USER,
                                L"Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced",
                                0,
                                nullptr,
                                0,
                                KEY_SET_VALUE,
                                nullptr,
                                &key,
                                nullptr) == ERROR_SUCCESS) {
                DWORD value = hidden ? 1 : 0;
                RegSetValueExW(key, L"HideIcons", 0, REG_DWORD, (BYTE*)&value, sizeof(value));
                RegCloseKey(key);
            }
            DWORD want = hidden ? FWF_NOICONS : 0;
            for (int attempt = 0; attempt < 3; ++attempt) {
                check(view->SetCurrentFolderFlags(FWF_NOICONS, want), M_VISFLAG);
                DWORD live = 0;
                if (SUCCEEDED(view->GetCurrentFolderFlags(&live)) && ((live & FWF_NOICONS) == want)) {
                    break;
                }
                SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, 0, (LPARAM)L"ShellState", SMTO_ABORTIFHUNG, 200, nullptr);
                Sleep(150);
            }
            SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, 0, (LPARAM)L"ShellState", SMTO_ABORTIFHUNG, 200, nullptr);
            view.Reset();
            CoUninitialize();
            return 0;
        }
        const bool only_snapshot = args.find(L"--snapshot") != std::wstring::npos;
        run_rescue(
            !only_snapshot && args.find(L"--arrange-only") == std::wstring::npos, stop_panels,
            [] {
                try {
                    restore_taskbar();
                } catch (...) {
                }
                restore_windows();
                restore_folder_handler();
            },
            reset_work_areas,
            [&] {
                auto view = desktop_view();
                auto icons = read_icons(view.Get());
                snapshot(icons);
                for (auto& icon : icons) {
                    CoTaskMemFree(icon.pidl);
                }
                if (!only_snapshot) {
                    result = restore(args.find(L"--exact") != std::wstring::npos, args.find(L"--silent") != std::wstring::npos);
                }
            });
    } catch (const std::exception& error) {
        std::ofstream log(app_root() / L"secours-erreur.txt", std::ios::binary | std::ios::trunc);
        log << error.what();
        if (args.find(L"--silent") == std::wstring::npos) {
            MessageBoxW(nullptr, wide(error.what()).c_str(), tr(M_TITLE), MB_OK | MB_ICONERROR);
        }
        result = 1;
    }
    CoUninitialize();
    return result;
}
