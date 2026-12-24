// Menu « Regrouper par » (Affichage et menu de fond).
using System;
using System.Linq;

namespace WinlestiaFiles;

public partial class MainWindow
{
    // Identifiants relatifs : 0 à 4 critère, 5 et 6 ordre, 7 et 8 tout réduire ou développer.
    NativeMenu.Item GroupMenu(uint at)
    {
        var spec = Active.Group;
        bool on = spec.By != GroupBy.None;
        NativeMenu.Item By(GroupBy by, string text) => new(at + (uint)by, text, spec.By == by);
        return new(at + 9, Words.Of("Group by", "Regrouper par", "Agrupar por", "Группировать"), Sub: new NativeMenu.Item?[]
        {
            By(GroupBy.None, Words.Of("None", "Aucun", "Ninguno", "Нет")), null,
            By(GroupBy.Name, L.T("sort.name")), By(GroupBy.Modified, L.T("sort.modified")), By(GroupBy.Type, L.T("sort.type")),
            By(GroupBy.Size, L.T("sort.size")), null,
            new(at + 5, Words.Of("Ascending", "Croissant", "Ascendente", "По возрастанию"), on && spec.Ascending, !on),
            new(at + 6, Words.Of("Descending", "Décroissant", "Descendente", "По убыванию"), on && !spec.Ascending, !on), null,
            new(at + 7, Words.Of("Collapse all", "Tout réduire", "Contraer todo", "Свернуть все"), false, !on),
            new(at + 8, Words.Of("Expand all", "Tout développer", "Expandir todo", "Развернуть все"), false, !on)
        });
    }

    void RunGroupMenu(uint id)
    {
        if (id <= 4)
            SetGroup(GroupSpec.For((GroupBy)id));
        else if (id is 5 or 6)
            SetGroup(Active.Group with
            {
                Ascending = id == 5
            });
        else if (id is 7 or 8)
            ActivePane.CollapseAll(id == 7);
    }

    internal void SetGroup(GroupSpec spec)
    {
        if (spec.By == GroupBy.None)
            spec = GroupSpec.None;
        Active.SetGroup(spec);
        ActivePane.SyncGroups();
        RememberView(Active);
    }
}
