using BingoTico.Data;
using BingoTico.Hubs;
using BingoTico.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.RateLimiting;

namespace BingoTico.Controllers;

[ApiController]
[Route("api/games")]
[AutoValidateAntiforgeryToken]
public sealed class GamesController(BingoService service, IHubContext<BingoHub> hub, PlayerPresence presence) : ControllerBase
{
    public record JoinRequest(string? Name);
    public record RecoverRequest(string? Role, string? Token);

    private void SetCredential(string key, string token) =>
        Response.Cookies.Append(key, token, new CookieOptions
        {
            HttpOnly = true, Secure = Request.IsHttps, SameSite = SameSiteMode.Strict,
            IsEssential = true, MaxAge = TimeSpan.FromDays(365),
            Path = Request.PathBase.HasValue ? Request.PathBase.Value : "/"
        });

    private bool IsHost(Game game) =>
        BingoService.Matches(Request.Cookies[BingoService.HostCookie(game.Code)], game.HostTokenHash);
    private Player? CurrentPlayer(Game game) => game.Players.SingleOrDefault(p =>
        BingoService.Matches(Request.Cookies[BingoService.PlayerCookie(game.Code)], p.TokenHash));
    private Task Notify(Game game) => hub.Clients.Group(game.Code).SendAsync("GameChanged");

    [HttpPost]
    public async Task<IActionResult> Create()
    {
        var (game, token) = await service.Create();
        SetCredential(BingoService.HostCookie(game.Code), token);
        return Ok(new { game.Code, token, role = "host" });
    }

    [HttpGet("{code}")]
    [DisableRateLimiting]
    public async Task<IActionResult> State(string code)
    {
        var game = await service.FindGame(BingoService.NormalizeCode(code));
        if (game is null) return NotFound(new { error = "Partida no encontrada." });
        var player = CurrentPlayer(game);
        var isHost = IsHost(game);
        var connected = isHost ? presence.ConnectedPlayers(game.Code) : null;
        var draws = game.Draws.OrderBy(d => d.Position).Select(d => d.Number).ToArray();
        return Ok(new
        {
            game.Code,
            isHost,
            connectedPlayers = connected is null ? null : game.Players.Where(p => connected.Contains(p.Id))
                .OrderBy(p => p.Name).ThenBy(p => p.Id)
                .Select(p => new { p.Name, participationCode = p.Id.ToString("N").ToUpperInvariant() }).ToArray(),
            player = player is null ? null : new { player.Name, participationCode = player.Id.ToString("N").ToUpperInvariant(), card = player.Card.Split(',').Select(int.Parse).ToArray() },
            playerCount = game.Players.Count,
            draws,
            current = draws.LastOrDefault(),
            saying = draws.Length == 0 ? "" : BingoRules.Saying(draws[^1]),
            winner = game.Players.FirstOrDefault(p => p.Id == game.WinnerId)?.Name,
            ended = game.WinnerId.HasValue
        });
    }

    [HttpGet("{code}/players/{participationCode}/card")]
    public async Task<IActionResult> InspectCard(string code, string participationCode)
    {
        var game = await service.FindGame(BingoService.NormalizeCode(code));
        if (game is null) return NotFound(new { error = "Partida no encontrada." });
        if (!IsHost(game)) return StatusCode(StatusCodes.Status403Forbidden, new { error = "Solo el anfitrión de esta partida puede consultar cartones." });
        if (!Guid.TryParseExact(participationCode, "N", out var playerId))
            return BadRequest(new { error = "El código de participación debe tener 32 caracteres hexadecimales." });
        var player = game.Players.SingleOrDefault(p => p.Id == playerId);
        if (player is null) return NotFound(new { error = "No existe un participante con ese código en esta partida." });
        return Ok(new
        {
            player.Name,
            card = player.Card.Split(',').Select(int.Parse).ToArray(),
            draws = game.Draws.OrderBy(d => d.Position).Select(d => d.Number).ToArray()
        });
    }

    [HttpPost("{code}/join")]
    public async Task<IActionResult> Join(string code, JoinRequest request)
    {
        var game = await service.FindGame(BingoService.NormalizeCode(code));
        if (game is null) return NotFound(new { error = "Partida no encontrada." });
        if (game.WinnerId.HasValue) return Conflict(new { error = "La partida ya terminó." });
        if (CurrentPlayer(game) is not null) return Conflict(new { error = "Ya tenés un cartón en este navegador." });
        var name = request.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 60)
            return BadRequest(new { error = "Ingresá un nombre de 1 a 60 caracteres." });
        try
        {
            var (_, token) = await service.Join(game, name);
            SetCredential(BingoService.PlayerCookie(game.Code), token);
            await Notify(game);
            return Ok(new { game.Code, token, role = "player" });
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new { error = "La partida cambió. Intentá de nuevo." }); }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: 1555 or 2067 })
        { return Conflict(new { error = "La partida cambió. Intentá de nuevo." }); }
    }

    [HttpPost("{code}/recover")]
    public async Task<IActionResult> Recover(string code, RecoverRequest request)
    {
        var game = await service.FindGame(BingoService.NormalizeCode(code));
        if (game is null) return NotFound(new { error = "Partida no encontrada." });
        if (request.Token is null || request.Token.Length != 64 || !request.Token.All(Uri.IsHexDigit))
            return BadRequest(new { error = "Enlace de recuperación inválido." });
        var token = request.Token.ToUpperInvariant();
        if (request.Role == "host" && BingoService.Matches(token, game.HostTokenHash))
            SetCredential(BingoService.HostCookie(game.Code), token);
        else if (request.Role == "player" && game.Players.Any(p => BingoService.Matches(token, p.TokenHash)))
            SetCredential(BingoService.PlayerCookie(game.Code), token);
        else return Unauthorized(new { error = "Enlace de recuperación inválido." });
        return Ok(new { game.Code });
    }

    [HttpPost("{code}/draw")]
    public async Task<IActionResult> Draw(string code)
    {
        var game = await service.FindGame(BingoService.NormalizeCode(code));
        if (game is null) return NotFound(new { error = "Partida no encontrada." });
        if (!IsHost(game)) return StatusCode(StatusCodes.Status403Forbidden);
        if (game.WinnerId.HasValue) return Conflict(new { error = "La partida ya terminó." });
        try
        {
            await service.DrawNext(game);
            await Notify(game);
            return Ok();
        }
        catch (DbUpdateConcurrencyException) { return Conflict(new { error = "La partida cambió. Intentá de nuevo." }); }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: 1555 or 2067 })
        { return Conflict(new { error = "La partida cambió. Intentá de nuevo." }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message }); }
    }

}
