// Remplaçants des journaux de Fichiers pour les moteurs liés dans ce projet (App et Perf tirent toute l'application et ses réglages).
using System;

namespace WinlestiaFiles;

internal static class App
{
    internal static void LogLine(string line) { }
    internal static void CrashLog(Exception ex) { }
}

internal static class Perf
{
    internal static void Log(string line) { }
}
