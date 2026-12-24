// Textes en / fr : bilan d'une extraction interrompue (fichiers déjà remplacés, éléments laissés sur place) et refus de glisser.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WinlestiaFiles;

internal static class ArchiveUndoText
{
    // null = tout a été remis en état.
    internal static string? For(ExtractJournal journal)
    {
        bool fr = L.Lang == "fr";
        var parts = new List<string>();
        if (journal.Replaced.Count > 0)
            parts.Add(string.Format(L.Culture, fr
                ? "Attention : {0} fichier(s) existant(s) avaient déjà été remplacés et ne peuvent pas être rétablis : {1}"
                : "Warning: {0} existing file(s) had already been replaced and cannot be restored: {1}",
                journal.Replaced.Count, Names(journal.Replaced)));
        if (journal.Left.Count > 0)
            parts.Add(string.Format(L.Culture, fr
                ? "{0} fichier(s) extrait(s), modifiés ou ouverts entre-temps, ont été laissés sur place : {1}"
                : "{0} extracted file(s) changed or opened meanwhile were left in place: {1}",
                journal.Left.Count, Names(journal.Left)));
        return parts.Count == 0 ? null : string.Join("\n\n", parts);
    }

    // Glisser refusé : la raison, et la commande qui, elle, fonctionne.
    internal static string DragRefused(DragKind kind)
    {
        bool fr = L.Lang == "fr";
        string why = kind switch
        {
            DragKind.Suspicious => fr ? "Contenu anormalement volumineux" : "Unusually large contents",
            DragKind.LongNames => fr ? "Noms trop longs pour un glisser" : "Names too long to drag",
            _ => fr ? "Archive trop longue à lire pour un glisser" : "Archive too slow to read for a drag"
        };
        return why + (fr ? " : utilisez « " : ": use “") + L.T("zip.extractall") + (fr ? " »" : "”");
    }

    static string Names(List<string> paths) => string.Join(", ", paths.Take(5).Select(p => Path.GetFileName(p)))
        + (paths.Count > 5 ? "…" : "");
}
