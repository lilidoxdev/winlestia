// Rend les dossiers à Windows sans .NET (secours natif) : mêmes règles et même sauvegarde que installer/Restore-FolderHandler.ps1.
// Testée sur une racine d'essai par tests/native/RecoveryTests.cpp.
#pragma once
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <cwchar>
#include <cwctype>
#include <fstream>
#include <map>
#include <sstream>
#include <string>
#include <vector>
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "shlwapi.lib")

// Lecteur JSON minimal pour handler-backup.json : objets, chaînes et littéraux.
struct JsonValue {
    std::wstring text;
    std::map<std::wstring, JsonValue> members;
    const JsonValue* get(const wchar_t* name) const {
        auto found = members.find(name);
        return found == members.end() ? nullptr : &found->second;
    }
    bool is_true(const wchar_t* name) const { auto v = get(name); return v && v->text == L"true"; }
    std::wstring str(const wchar_t* name) const { auto v = get(name); return v ? v->text : L""; }
};

inline bool json_parse(const std::wstring& s, size_t& i, JsonValue& out, int depth = 0) {
    auto space = [&] { while (i < s.size() && iswspace(s[i])) ++i; };
    auto string = [&](std::wstring& text) {
        if (i >= s.size() || s[i] != L'"') return false;
        for (++i; i < s.size(); ++i) {
            wchar_t c = s[i];
            if (c == L'"') { ++i; return true; }
            if (c == L'\\') {
                if (++i >= s.size()) return false;
                c = s[i];
                if (c == L'u') {
                    if (i + 4 >= s.size()) return false;
                    c = (wchar_t)wcstoul(s.substr(i + 1, 4).c_str(), nullptr, 16);
                    i += 4;
                } else if (c == L'n') c = L'\n';
                else if (c == L't') c = L'\t';
                else if (c == L'r') c = L'\r';
                else if (c == L'b') c = L'\b';
                else if (c == L'f') c = L'\f';
            }
            text += c;
        }
        return false;
    };
    space();
    if (i >= s.size() || depth > 8) return false;
    if (s[i] == L'"') return string(out.text);
    if (s[i] != L'{') {
        while (i < s.size() && s[i] != L',' && s[i] != L'}' && !iswspace(s[i])) out.text += s[i++];
        return !out.text.empty();
    }
    ++i;
    space();
    if (i < s.size() && s[i] == L'}') { ++i; return true; }
    for (;;) {
        std::wstring name;
        space();
        if (!string(name)) return false;
        space();
        if (i >= s.size() || s[i++] != L':') return false;
        if (!json_parse(s, i, out.members[name], depth + 1)) return false;
        space();
        if (i >= s.size()) return false;
        if (s[i] == L'}') { ++i; return true; }
        if (s[i++] != L',') return false;
    }
}

// Sauvegarde absente ou illisible : objet vide (on ne retire alors que nos propres clés).
inline JsonValue read_backup(const std::wstring& path) {
    std::ifstream file(path.c_str(), std::ios::binary);
    std::stringstream bytes;
    bytes << file.rdbuf();
    std::string utf8 = bytes.str();
    if (utf8.rfind("\xEF\xBB\xBF", 0) == 0) utf8.erase(0, 3);
    std::wstring text(MultiByteToWideChar(CP_UTF8, 0, utf8.data(), (int)utf8.size(), nullptr, 0), 0);
    MultiByteToWideChar(CP_UTF8, 0, utf8.data(), (int)utf8.size(), text.data(), (int)text.size());
    JsonValue root;
    size_t i = 0;
    return json_parse(text, i, root) ? root : JsonValue{};
}

inline bool read_default(HKEY root, const std::wstring& path, std::wstring& value) {
    DWORD bytes = 0;
    const DWORD flags = RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ | RRF_NOEXPAND;
    if (RegGetValueW(root, path.c_str(), L"", flags, nullptr, nullptr, &bytes) != ERROR_SUCCESS) return false;
    std::wstring buffer(bytes / sizeof(wchar_t) + 1, 0);
    if (RegGetValueW(root, path.c_str(), L"", flags, nullptr, buffer.data(), &bytes) != ERROR_SUCCESS) return false;
    value = buffer.c_str();
    return true;
}

inline void remove_if_empty(HKEY root, const std::wstring& path) {
    HKEY key = nullptr;
    if (RegOpenKeyExW(root, path.c_str(), 0, KEY_READ, &key) != ERROR_SUCCESS) return;
    DWORD keys = 1, values = 1;
    const bool read = RegQueryInfoKeyW(key, nullptr, nullptr, nullptr, &keys, nullptr, nullptr, &values, nullptr, nullptr, nullptr,
        nullptr) == ERROR_SUCCESS;
    RegCloseKey(key);
    if (read && keys == 0 && values == 0) RegDeleteKeyW(root, path.c_str());
}

// Faux si une écriture a échoué : la sauvegarde reste, comme lorsqu'une cible est ignorée. Le témoin « handler-rescued.flag » à
// côté d'elle fait désactiver l'option par le backend au lieu de réinscrire Fichiers.
inline bool restore_folders(HKEY root, const std::wstring& classes, const std::wstring& backup_path, std::vector<std::wstring> exes) {
    HANDLE mutex = CreateMutexW(nullptr, FALSE, L"Local\\WinlestiaFilesHandler");
    if (mutex) WaitForSingleObject(mutex, 15000);
    const bool saved = GetFileAttributesW(backup_path.c_str()) != INVALID_FILE_ATTRIBUTES;
    const JsonValue backup = read_backup(backup_path);
    if (!backup.str(L"Exe").empty()) exes.push_back(backup.str(L"Exe"));
    const JsonValue* entries = backup.get(L"Entries");
    bool active = saved, skipped = false, failed = false, changed = false;
    for (const wchar_t* target : {L"Directory", L"Drive", L"CompressedFolder"}) {
        const std::wstring shell_path = classes + L"\\" + target + L"\\shell";
        std::wstring current, line;
        const bool has = read_default(root, shell_path, current);
        const bool mine = has && _wcsicmp(current.c_str(), L"winlestia") == 0;
        active = active || mine;
        HKEY shell = nullptr;
        const LSTATUS opened = RegOpenKeyExW(root, shell_path.c_str(), 0, KEY_READ | KEY_WRITE | DELETE, &shell);
        if (opened != ERROR_SUCCESS) {
            failed = failed || opened != ERROR_FILE_NOT_FOUND;
            continue;
        }
        if (read_default(root, shell_path + L"\\winlestia\\command", line) && !line.empty()) {
            bool ours = false;
            for (const auto& exe : exes) {
                const std::wstring quoted = L"\"" + exe + L"\"";
                ours = ours || _wcsnicmp(line.c_str(), quoted.c_str(), quoted.size()) == 0;
            }
            if (!ours) {
                skipped = true;
                RegCloseKey(shell);
                continue;
            }
        }
        const JsonValue* entry = entries ? entries->get(target) : nullptr;
        LSTATUS status = ERROR_SUCCESS;
        if (entry && entry->is_true(L"DefaultExisted") && (!has || mine)) {
            const std::wstring value = entry->str(L"Default");
            status = RegSetValueExW(shell, L"", 0, entry->str(L"DefaultKind") == L"ExpandString" ? REG_EXPAND_SZ : REG_SZ,
                (const BYTE*)value.c_str(), (DWORD)((value.size() + 1) * sizeof(wchar_t)));
            changed = true;
        } else if (mine) {
            status = RegDeleteValueW(shell, L"");
            changed = true;
        }
        // Le verbe ne part qu'une fois le défaut rendu : jamais un défaut nommant un verbe absent.
        if (status == ERROR_SUCCESS) {
            status = SHDeleteKeyW(shell, L"winlestia");
            if (status == ERROR_SUCCESS) changed = true;
            else if (status == ERROR_FILE_NOT_FOUND) status = ERROR_SUCCESS;
        }
        RegCloseKey(shell);
        if (status != ERROR_SUCCESS) {
            failed = true;
            continue;
        }
        if (entry) {
            if (!entry->is_true(L"ShellExisted")) remove_if_empty(root, shell_path);
            if (!entry->is_true(L"ParentExisted")) remove_if_empty(root, classes + L"\\" + target);
        }
    }
    if (saved && !skipped && !failed) DeleteFileW(backup_path.c_str());
    if (active) {
        const std::wstring folder = backup_path.substr(0, backup_path.find_last_of(L"\\/"));
        SHCreateDirectoryExW(nullptr, folder.c_str(), nullptr);
        std::ofstream flag((folder + L"\\handler-rescued.flag").c_str(), std::ios::binary | std::ios::trunc);
    }
    if (changed && classes == L"Software\\Classes") SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSHNOWAIT, nullptr, nullptr);
    if (mutex) {
        ReleaseMutex(mutex);
        CloseHandle(mutex);
    }
    return !failed;
}
