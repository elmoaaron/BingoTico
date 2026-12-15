using BingoTico.Services;
using Microsoft.AspNetCore.SignalR;

namespace BingoTico.Hubs;

public sealed class BingoHub(BingoService service, PlayerPresence presence) : Hub
{
    public async Task JoinGame(string code)
    {
        code = BingoService.NormalizeCode(code);
        if (code.Length != 8 || !code.All(char.IsAsciiLetterOrDigit))
            throw new HubException("Código inválido.");
        await Groups.AddToGroupAsync(Context.ConnectionId, code);
    }

    public async Task RegisterPlayer(string code)
    {
        code = BingoService.NormalizeCode(code);
        if (code.Length != 8 || !code.All(char.IsAsciiLetterOrDigit))
            throw new HubException("Código inválido.");
        var game = await service.FindGame(code);
        if (game is null) throw new HubException("Partida no encontrada.");
        var token = Context.GetHttpContext()?.Request.Cookies[BingoService.PlayerCookie(code)];
        var player = game.Players.SingleOrDefault(p => BingoService.Matches(token, p.TokenHash));
        if (player is null) return;
        var (removed, added) = presence.Register(Context.ConnectionId, code, player.Id, Context.ConnectionAborted);
        if (removed is not null) await Clients.Group(removed).SendAsync("GameChanged");
        if (added is not null) await Clients.Group(added).SendAsync("GameChanged");
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var code = presence.Remove(Context.ConnectionId);
        if (code is not null) await Clients.Group(code).SendAsync("GameChanged");
        await base.OnDisconnectedAsync(exception);
    }
}
