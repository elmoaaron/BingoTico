using BingoTico.Services;

namespace Tests;

public class PlayerPresenceTests
{
    [Fact]
    public void RegistrationIsIdempotentAndCancelledConnectionCannotReappear()
    {
        var presence = new PlayerPresence();
        var player = Guid.NewGuid();
        Assert.Equal((null, "GAME1234"), presence.Register("one", "GAME1234", player, CancellationToken.None));
        Assert.Equal((null, null), presence.Register("one", "GAME1234", player, CancellationToken.None));
        Assert.Equal((null, null), presence.Register("two", "GAME1234", player, CancellationToken.None));
        Assert.Null(presence.Remove("one"));
        Assert.Contains(player, presence.ConnectedPlayers("GAME1234"));
        Assert.Equal("GAME1234", presence.Remove("two"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Equal((null, null), presence.Register("two", "GAME1234", player, cancelled.Token));
        Assert.Empty(presence.ConnectedPlayers("GAME1234"));
    }
}
