using BingoTico.Data;
using BingoTico.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Tests;

public class PersistenceTests
{
    [Fact]
    public async Task DrawingExhaustsAllBallsAndRejectsStaleUpdates()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<BingoDbContext>().UseSqlite(connection).Options;
        await using var first = new BingoDbContext(options);
        await first.Database.EnsureCreatedAsync();
        var service = new BingoService(first);
        var (game, _) = await service.Create();
        await using var stale = new BingoDbContext(options);
        var oldGame = await new BingoService(stale).FindGame(game.Code);
        await service.Join(game, "Ana");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => new BingoService(stale).Join(oldGame!, "Beto"));
        first.ChangeTracker.Clear();
        for (var i = 0; i < 75; i++)
        {
            var fresh = await service.FindGame(game.Code);
            await service.DrawNext(fresh!);
            first.ChangeTracker.Clear();
        }
        var final = await service.FindGame(game.Code);
        Assert.Equal(75, final!.Draws.Select(d => d.Number).Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 75), final.Draws.Select(d => d.Position).OrderBy(n => n));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.DrawNext(final));
    }
}
