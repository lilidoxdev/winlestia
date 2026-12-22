// Winlestia Link : machine à états d'association KDE Connect (acceptation, refus, expiration, déconnexion, paquets non associés).
using System;
using PanneauxGlass.Link.KdeConnect;
namespace Winlestia.Tests.Link;

public class PairingMachineTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
    static PairingMachine Machine(bool paired = false) => new(paired, () => Now);

    [Fact]
    public void PeerRequestWaitsForTheUserAndIsNeverAutoAccepted()
    {
        var m = Machine();
        Assert.Equal(PairEffect.AskUser, m.OnPeerPair(true, Now.ToUnixTimeSeconds()));
        Assert.Equal(PairState.Pending, m.State);
        Assert.False(m.IsPaired);
    }

    [Fact]
    public void UserAcceptPersistsAndAnswersTrue()
    {
        var m = Machine();
        m.OnPeerPair(true, Now.ToUnixTimeSeconds());
        Assert.Equal(PairEffect.SendAccept | PairEffect.Persist, m.UserDecision(true));
        Assert.True(m.IsPaired);
    }

    [Fact]
    public void UserRejectAnswersFalseAndStaysUnpaired()
    {
        var m = Machine();
        m.OnPeerPair(true, Now.ToUnixTimeSeconds());
        Assert.Equal(PairEffect.SendReject, m.UserDecision(false));
        Assert.Equal(PairState.Unpaired, m.State);
        Assert.Equal(PairEffect.None, m.UserDecision(true));
    }

    [Fact]
    public void RequestTimeoutRejectsOnlyTheSameEpoch()
    {
        var m = Machine();
        m.OnPeerPair(true, Now.ToUnixTimeSeconds());
        int stale = m.Epoch;
        m.UserDecision(false);
        m.OnPeerPair(true, Now.ToUnixTimeSeconds());
        Assert.Equal(PairEffect.None, m.Expire(stale));
        Assert.Equal(PairState.Pending, m.State);
        Assert.Equal(PairEffect.SendReject, m.Expire(m.Epoch));
        Assert.Equal(PairState.Unpaired, m.State);
    }

    [Theory]
    [InlineData(1801)]
    [InlineData(-1801)]
    public void TimestampMoreThan30MinutesOffIsDiscarded(int skew)
    {
        var m = Machine();
        Assert.Equal(PairEffect.None, m.OnPeerPair(true, Now.ToUnixTimeSeconds() + skew));
        Assert.Equal(PairState.Unpaired, m.State);
    }

    [Fact]
    public void TimestampWithinToleranceIsKept()
    {
        var m = Machine();
        long ts = Now.ToUnixTimeSeconds() - 1700;
        Assert.Equal(PairEffect.AskUser, m.OnPeerPair(true, ts));
        Assert.Equal(ts, m.Timestamp);
    }

    [Fact]
    public void OurRequestBecomesPairedWhenThePeerAnswersTrue()
    {
        var m = Machine();
        Assert.Equal(PairEffect.SendRequest, m.UserRequest());
        Assert.Equal(Now.ToUnixTimeSeconds(), m.Timestamp);
        Assert.Equal(PairEffect.Persist, m.OnPeerPair(true, null));
        Assert.True(m.IsPaired);
    }

    [Fact]
    public void OurRequestRejectedByThePeerGoesBack()
    {
        var m = Machine();
        m.UserRequest();
        Assert.Equal(PairEffect.None, m.OnPeerPair(false, null));
        Assert.Equal(PairState.Unpaired, m.State);
    }

    [Fact]
    public void OurRequestTimesOutWithAReject()
    {
        var m = Machine();
        m.UserRequest();
        Assert.Equal(PairEffect.SendReject, m.Expire(m.Epoch));
        Assert.Equal(PairState.Unpaired, m.State);
    }

    [Fact]
    public void UnpairFromEitherSideForgetsTheDevice()
    {
        var local = Machine(true);
        Assert.Equal(PairEffect.SendReject | PairEffect.Forget, local.Unpair());
        Assert.Equal(PairState.Unpaired, local.State);
        var remote = Machine(true);
        Assert.Equal(PairEffect.Forget, remote.OnPeerPair(false, null));
        Assert.False(remote.IsPaired);
    }

    [Fact]
    public void PairRequestFromAnAlreadyPairedDeviceIsIgnored()
    {
        var m = Machine(true);
        Assert.Equal(PairEffect.None, m.OnPeerPair(true, Now.ToUnixTimeSeconds()));
        Assert.True(m.IsPaired);
    }

    [Fact]
    public void DisconnectionAbandonsPendingRequestsButKeepsPairing()
    {
        var pending = Machine();
        pending.OnPeerPair(true, Now.ToUnixTimeSeconds());
        pending.Disconnected();
        Assert.Equal(PairState.Unpaired, pending.State);
        var paired = Machine(true);
        paired.Disconnected();
        Assert.True(paired.IsPaired);
    }

    [Theory]
    [InlineData("kdeconnect.battery")]
    [InlineData("kdeconnect.share.request")]
    [InlineData("kdeconnect.ping")]
    [InlineData("kdeconnect.clipboard")]
    public void PacketsFromUnpairedDevicesAreDropped(string type)
    {
        Assert.False(Machine().Allows(type));
        Assert.True(Machine().Allows("kdeconnect.pair"));
        Assert.True(Machine(true).Allows(type));
    }
}
