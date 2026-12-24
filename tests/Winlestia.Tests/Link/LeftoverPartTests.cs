using System;
using System.IO;
using System.Linq;
using PanneauxGlass.Link;
using Xunit;

namespace Winlestia.Tests.Link;

public class LeftoverPartTests
{
    [Fact]
    public void OnlyWinlestiaPartFilesAreRemoved()
    {
        string dir = Directory.CreateTempSubdirectory("wl-part-").FullName;
        try
        {
            string ours;
            FileNameSanitizer.CreatePart(dir, out ours, out _).Dispose();
            string[] foreign = { "film.mkv.part", Guid.NewGuid().ToString("N") + ".part", "winlestia-recv-notes.part" };
            foreach (string name in foreign)
                File.WriteAllText(Path.Combine(dir, name), "x");
            FileNameSanitizer.RemoveLeftoverParts(dir);
            Assert.False(File.Exists(ours));
            Assert.Equal(foreign.Order(), Directory.GetFiles(dir).Select(p => Path.GetFileName(p)).Order());
        }
        finally { Directory.Delete(dir, true); }
    }
}
