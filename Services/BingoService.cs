using System.Security.Cryptography;
using System.Text;
using BingoTico.Data;
using Microsoft.EntityFrameworkCore;

namespace BingoTico.Services;

public sealed class BingoService(BingoDbContext db)
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    public static bool Matches(string? token, string hash) =>
        token is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(hash));
    public static string NewCode() => string.Concat(Enumerable.Range(0, 8)
        .Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]));
    public static string NormalizeCode(string? code) => (code ?? "").Trim().ToUpperInvariant();
    public static string HostCookie(string code) => $"bt-host-{code}";
    public static string PlayerCookie(string code) => $"bt-player-{code}";

    public Task<Game?> FindGame(string code) => db.Games
        .Include(g => g.Players).Include(g => g.Draws).AsSplitQuery()
        .SingleOrDefaultAsync(g => g.Code == code);

    public async Task<(Game Game, string Token)> Create()
    {
        var token = NewToken();
        var game = new Game { Id = Guid.NewGuid(), Code = NewCode(), HostTokenHash = Hash(token), CreatedUtc = DateTime.UtcNow };
        db.Games.Add(game);
        await db.SaveChangesAsync();
        return (game, token);
    }

    public async Task<(Player Player, string Token)> Join(Game game, string name)
    {
        var token = NewToken();
        string card;
        do { card = string.Join(",", BingoRules.CreateCard()); }
        while (game.Players.Any(p => p.Card == card));
        var player = new Player { Id = Guid.NewGuid(), GameId = game.Id, Name = name, TokenHash = Hash(token), Card = card };
        game.Revision++;
        db.Players.Add(player);
        await db.SaveChangesAsync();
        return (player, token);
    }

    public async Task DrawNext(Game game)
    {
        var remaining = Enumerable.Range(1, 75).Except(game.Draws.Select(d => d.Number)).ToArray();
        if (remaining.Length == 0) throw new InvalidOperationException("Ya salieron las 75 bolas.");
        var number = remaining[RandomNumberGenerator.GetInt32(remaining.Length)];
        game.Revision++;
        db.Draws.Add(new Draw { GameId = game.Id, Number = number, Position = game.Draws.Count + 1 });
        await db.SaveChangesAsync();
    }

}
