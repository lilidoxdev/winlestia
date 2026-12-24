// C#12 / Signaux d'un second processus attendus sans sondage.
using System.Threading;
using PanneauxGlass;
using Xunit;
namespace Winlestia.Tests;

public class SignalWaitsTests
{
    [Fact]
    public void ARaisedSignalRunsItsActionUntilDisposed()
    {
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset);
        using var raised = new AutoResetEvent(false);
        var waits = new SignalWaits();
        waits.Add(null, () => { });
        signal.Set();   // levé avant l'attente : pas perdu
        waits.Add(signal, () => raised.Set());
        Assert.True(raised.WaitOne(5000));
        signal.Set();
        Assert.True(raised.WaitOne(5000));
        waits.Dispose();
        signal.Set();
        Assert.False(raised.WaitOne(200));
    }
}
