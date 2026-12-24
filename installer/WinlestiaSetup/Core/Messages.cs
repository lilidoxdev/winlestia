using System.Collections.Generic;
using System.Globalization;

namespace WinlestiaSetup;

static class Messages
{
    static readonly Dictionary<string, (string Fr, string En)> Table = new()
    {
        ["ok"] = ("Terminé.", "Done."),
        ["cancelled"] = ("Annulé. Rien n'a été modifié.", "Cancelled. Nothing was changed."),
        ["err.nopayload"] = ("Ce programme ne contient pas les fichiers de Winlestia. Téléchargez WinlestiaSetup.exe.",
            "This program does not contain the Winlestia files. Download WinlestiaSetup.exe."),
        ["err.payload"] = ("Le contenu de l'installateur est abîmé.", "The installer content is damaged."),
        ["err.folder"] = ("Ce dossier ne peut pas être utilisé.", "This folder cannot be used."),
        ["err.space"] = ("Espace disque insuffisant.", "Not enough disk space."),
        ["err.close"] = ("Winlestia n'a pas pu être fermé. Fermez-le puis réessayez.",
            "Winlestia could not be closed. Close it and try again."),
        ["err.locked"] = ("Un fichier est utilisé par un autre programme. Fermez-le puis réessayez.",
            "A file is in use by another program. Close it and try again."),
        ["err.failed"] = ("L'opération a échoué. L'installation précédente a été remise en place.",
            "The operation failed. The previous installation was put back."),
        ["err.partial"] = ("L'opération a échoué en cours de route. Relancez l'installateur pour réparer.",
            "The operation failed midway. Run the installer again to repair."),
        ["err.os"] = ("Winlestia demande Windows 11 (build 22000 ou plus) 64 bits x64. Rien n'a été modifié.",
            "Winlestia needs Windows 11 (build 22000 or later), 64-bit x64. Nothing was changed."),
        ["err.busy"] = ("Une autre installation de Winlestia est déjà en cours.",
            "Another Winlestia setup is already running."),
        ["err.notours"] = ("Aucune installation de Winlestia reconnue dans ce dossier.",
            "No Winlestia installation was recognised in this folder."),
    };

    public static string Get(string code)
    {
        if (!Table.TryGetValue(code, out var m)) return code;
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? m.Fr : m.En;
    }
}
