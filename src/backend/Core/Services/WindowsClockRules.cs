// language: C# 12, file: WindowsClockRules.cs, target: Windows 11 / .NET 8, règles pures du réglage de l'heure (testables)
using System;
using System.Text.Json;

namespace PanneauxGlass;

// État de Windows lu sans élévation (heure automatique, démarrage et type de W32Time).
internal readonly record struct ClockState(bool Auto, int? Start, bool Delayed, string? Type);

internal static class WindowsClockRules
{
    internal const int MinYear = 2000, MaxYear = 2099;
    // Au-delà d'une heure devant l'invite UAC, la demande est périmée.
    internal const int MaxElapsedSeconds = 3600;

    // Issues : codes de sortie de la commande élevée ; Refused et NotApplied sont posés par notre processus.
    internal const int Ok = 0, Refused = 2, Stale = 3, SetTimeFailed = 5, AutoOffFailed = 6, RegistryFailed = 7,
        ServiceFailed = 8, NotApplied = 9;
    internal const int Declined = 1223;
    // Attente expirée : la commande élevée peut encore appliquer l'heure.
    internal const int Pending = 258;

    internal static bool InRange(long ticks) => ticks >= new DateTime(MinYear, 1, 1).Ticks && ticks < new DateTime(MaxYear + 1, 1, 1).Ticks;

    // Heure locale saisie -> UTC. Heure sautée (passage à l'heure d'été) : avancée de l'écart ; heure double : le décalage « keep »
    // s'il en fait partie, sinon la première.
    internal static DateTime ToUtc(DateTime local, TimeZoneInfo zone, TimeSpan? keep = null)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        TimeSpan offset;
        if (zone.IsInvalidTime(local))
            offset = zone.GetUtcOffset(local.AddHours(-3));
        else if (zone.IsAmbiguousTime(local))
        {
            var both = zone.GetAmbiguousTimeOffsets(local);
            offset = keep is TimeSpan kept && Array.IndexOf(both, kept) >= 0 ? kept : both[0] > both[1] ? both[0] : both[1];
        }
        else
            offset = zone.GetUtcOffset(local);
        return DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);
    }

    // Champs saisis -> date locale ; null hors bornes ou date impossible.
    internal static DateTime? LocalDate(int year, int month, int day, int hour, int minute, int second)
    {
        if (year < MinYear || year > MaxYear || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)
            || hour < 0 || hour > 23 || minute < 0 || minute > 59 || second < 0 || second > 59)
            return null;
        return new DateTime(year, month, day, hour, minute, second);
    }

    // Arguments de « clockSet » ; null si un champ manque, n'est pas un entier, ou si la date est impossible.
    internal static (DateTime Local, bool KeepOffset)? Request(JsonElement args)
    {
        int Part(string name) => args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            && v.GetDouble() is var d && d == Math.Floor(d) && Math.Abs(d) < 10_000 ? (int)d : -1;
        return LocalDate(Part("year"), Part("month"), Part("day"), Part("hour"), Part("minute"), Part("second")) is DateTime local
            && args.TryGetProperty("keepOffset", out var keep) && keep.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? (local, keep.GetBoolean()) : null;
    }

    // Automatique : le type n'est pas NoSync et le service w32time n'est pas désactivé (Start = 4).
    internal static bool IsAuto(string? type, int? start) =>
        !string.Equals(type, "NoSync", StringComparison.OrdinalIgnoreCase) && start is int mode && mode != 4;

    // Activation : seul un type absent ou NoSync devient NTP (NT5DS, AllSync sont conservés) ; null = ne rien écrire.
    internal static string? TypeToWrite(string? current) =>
        string.IsNullOrEmpty(current) || string.Equals(current, "NoSync", StringComparison.OrdinalIgnoreCase) ? "NTP" : null;

    // Valeur « start= » de sc.exe qui rétablit le démarrage d'avant ; null si inconnu.
    internal static string? StartArgument(int? start, bool delayed) => start switch
    {
        2 => delayed ? "delayed-auto" : "auto",
        3 => "demand",
        4 => "disabled",
        _ => null
    };

    internal static string ResultFor(int code) => code == Ok ? "ok" : code == Declined ? "declined" : code == Pending ? "unknown"
        : "failed";
}
