// Textes des moteurs NewItems, DriveActions, ShortcutOps et NetworkPlaces (en / fr, langue de L ; L n'est pas partiel).
// Appel : ExtrasText.T("id", arguments...). Identifiant inconnu -> l'identifiant lui-même.
using System.Collections.Generic;

namespace WinlestiaFiles;

internal static class ExtrasText
{
    static readonly Dictionary<string, (string En, string Fr)> Map = new()
    {
        ["new"] = ("New", "Nouveau"),
        ["new.base"] = ("New {0}", "Nouveau {0}"),
        ["new.shortcut"] = ("Shortcut", "Raccourci"),
        ["new.type"] = ("{0} file", "Fichier {0}"),
        ["new.badfolder"] = ("Nothing can be created here", "Impossible de créer un élément ici"),
        ["new.gone"] = ("The template for this file type is no longer available", "Le modèle de ce type de fichier n’est plus disponible"),
        ["new.wizard"] = ("The shortcut wizard could not be opened", "Impossible d’ouvrir l’assistant de raccourci"),

        ["drive.eject"] = ("Eject", "Éjecter"),
        ["drive.rename"] = ("Rename", "Renommer"),
        ["drive.format"] = ("Format…", "Formater…"),
        ["drive.optimize"] = ("Optimize…", "Optimiser…"),
        ["drive.clean"] = ("Disk Cleanup…", "Nettoyer…"),
        ["drive.disconnect"] = ("Disconnect", "Déconnecter"),
        ["drive.connect"] = ("Map network drive…", "Connecter un lecteur réseau…"),
        ["drive.ejected"] = ("You can now remove {0}", "Vous pouvez retirer {0}"),
        ["drive.inuse"] = ("{0} is in use. Close the files and windows that use it, then try again.",
            "{0} est en cours d’utilisation. Fermez les fichiers et les fenêtres qui l’utilisent, puis réessayez."),
        ["drive.inuseby"] = ("{0} is in use by {1}. Close it, then try again.",
            "{0} est en cours d’utilisation par {1}. Fermez-le, puis réessayez."),
        ["drive.denied"] = ("Windows denied access to {0}", "Windows a refusé l’accès à {0}"),
        ["drive.unsupported"] = ("This action is not available for {0}", "Cette action n’est pas disponible pour {0}"),
        ["drive.failed"] = ("Windows could not complete the action on {0} (error {1})",
            "Windows n’a pas pu terminer l’action sur {0} (erreur {1})"),
        ["drive.label.long"] = ("The name is limited to {0} characters", "Le nom est limité à {0} caractères"),
        ["drive.label.chars"] = ("The name contains forbidden characters", "Le nom contient des caractères interdits"),

        ["link.suffix"] = ("{0} - Shortcut", "{0} - Raccourci"),
        ["link.paste"] = ("Paste shortcut", "Coller le raccourci"),
        ["link.create"] = ("Create shortcut", "Créer un raccourci"),
        ["link.failed"] = ("The shortcut could not be created", "Impossible de créer le raccourci"),
        ["link.badfolder"] = ("A shortcut cannot be created here", "Impossible de créer un raccourci ici"),
        ["to.copy"] = ("Copy to…", "Copier vers…"),
        ["to.move"] = ("Move to…", "Déplacer vers…"),
        ["to.copy.title"] = ("Copy to", "Copier vers"),
        ["to.move.title"] = ("Move to", "Déplacer vers"),
        ["to.inside"] = ("The destination is inside the folder being copied or moved",
            "La destination se trouve dans le dossier à copier ou à déplacer"),
        ["to.readonly"] = ("This location is read-only", "Cet emplacement est en lecture seule"),
        ["drop.copy"] = ("Copy here", "Copier ici"),
        ["drop.move"] = ("Move here", "Déplacer ici"),
        ["drop.link"] = ("Create shortcuts here", "Créer les raccourcis ici"),
        ["drop.cancel"] = ("Cancel", "Annuler"),

        ["net.timeout"] = ("The network did not answer in time", "Le réseau n’a pas répondu à temps"),
        ["net.denied"] = ("Access to {0} was denied", "Accès à {0} refusé"),
        ["net.notfound"] = ("{0} cannot be found on the network", "{0} est introuvable sur le réseau"),
        ["net.failed"] = ("The network could not be read (error {0})", "Impossible de lire le réseau (erreur {0})"),
    };

    internal static IEnumerable<string> Ids => Map.Keys;

    internal static string T(string id, params object[] args)
    {
        if (!Map.TryGetValue(id, out var pair))
            return id;
        string s = L.Lang == "fr" ? pair.Fr : pair.En;
        return args.Length == 0 ? s : string.Format(L.Culture, s, args);
    }
}
