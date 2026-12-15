using System.Net;
using BingoTico.Data;
using BingoTico.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Tests;

public class SqliteStartupTests
{
    [Fact]
    public async Task StartupMigratesFileAndPreservesItAcrossRestarts()
    {
        var root = Path.Combine(Path.GetTempPath(), $"bingo-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "App_Data"));
        try
        {
            string code;
            string token;
            await using (var app = MakeApp(root))
            {
                using var client = app.CreateClient(new WebApplicationFactoryClientOptions
                    { BaseAddress = new Uri("https://localhost") });
                Assert.True(File.Exists(Path.Combine(root, "App_Data", "bingo.db")));
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/App_Data/bingo.db")).StatusCode);
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<BingoDbContext>();
                Assert.Single(await db.Database.GetAppliedMigrationsAsync());
                var service = scope.ServiceProvider.GetRequiredService<BingoService>();
                var created = await service.Create();
                code = created.Game.Code;
                token = created.Token;
                await service.Join(created.Game, "Persistente");
                await service.DrawNext(created.Game);
            }
            await using (var app = MakeApp(root))
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<BingoDbContext>();
                Assert.Single(await db.Database.GetAppliedMigrationsAsync());
                var game = await scope.ServiceProvider.GetRequiredService<BingoService>().FindGame(code);
                Assert.NotNull(game);
                Assert.True(BingoService.Matches(token, game.HostTokenHash));
                Assert.Equal("Persistente", Assert.Single(game.Players).Name);
                Assert.Single(game.Draws);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static WebApplicationFactory<Program> MakeApp(string root) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseContentRoot(root);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<BingoDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BingoDbContext>>();
                services.AddDbContext<BingoDbContext>(o => o.UseSqlite(
                    new SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "App_Data", "bingo.db") }.ToString()));
            });
        });
}
