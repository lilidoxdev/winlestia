// C# 12 / RescanRetry.cs / Relectures bornées après une erreur COM passagère (périphérique ou session tout juste apparus).
using System;
using System.Threading;
namespace PanneauxGlass;

// Trois essais de plus en plus espacés, puis abandon jusqu'à la prochaine notification : un périphérique défaillant en
// permanence ne provoque pas de relecture sans fin.
internal sealed class RescanRetry
{
    internal const int DelayMs = 2000, MaxTries = 3;
    int tries; long? due;
    internal void Completed(bool failed, long now)
    {
        if (!failed)
            Clear();
        else if (due == null && tries < MaxTries)
            due = now + (DelayMs << tries++);
    }
    internal bool TakeDue(long now)
    {
        if (due == null || now < due)
            return false;
        due = null;
        return true;
    }
    internal int Wait(long now) => due is long at ? (int)Math.Max(0, at - now) : Timeout.Infinite;
    // Une notification redonne les essais sans annuler celui qui est prévu.
    internal void Reset() => tries = 0;
    internal void Clear()
    {
        tries = 0;
        due = null;
    }
}
