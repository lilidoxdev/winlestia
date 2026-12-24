using System.Text.Json;
using PanneauxGlass;
using Xunit;

namespace Winlestia.Tests;

public class StateDeltaTests
{
    static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact]
    public void Etat_inchange_repond_vide_et_seule_la_section_modifiee_part()
    {
        var delta = new StateDelta();
        var first = delta.Next(Json("{\"a\":1,\"b\":{\"c\":2}}"), 0);
        Assert.False(first.Delta);
        Assert.Equal(2, first.State.Count);
        var same = delta.Next(Json("{\"a\":1,\"b\":{\"c\":2}}"), first.Revision);
        Assert.True(same.Delta);
        Assert.Empty(same.State);
        Assert.Equal(first.Revision, same.Revision);
        var changed = delta.Next(Json("{\"a\":3}"), same.Revision);
        Assert.Equal(new[] { "a" }, changed.State.Keys);
        Assert.Equal(new[] { "b" }, changed.Removed);
    }

    [Fact]
    public void Reconnexion_ou_revision_perimee_renvoie_l_etat_complet()
    {
        var delta = new StateDelta();
        var first = delta.Next(Json("{\"a\":1}"), 0);
        delta.Next(Json("{\"a\":2}"), first.Revision);
        foreach (long known in new[] { 0L, first.Revision })
        {
            var full = delta.Next(Json("{\"a\":2}"), known);
            Assert.False(full.Delta);
            Assert.Single(full.State);
        }
    }
}
