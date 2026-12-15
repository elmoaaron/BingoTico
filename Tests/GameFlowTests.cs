using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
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

public class GameFlowTests
{
    [Fact]
    public async Task GameCanBePlayedAndRecoveredWithoutTrustingClient()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<BingoDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BingoDbContext>>();
                services.AddDbContext<BingoDbContext>(o => o.UseSqlite(connection));
            });
        });
        using var host = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var player = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var recovered = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        await Prepare(host); await Prepare(player); await Prepare(recovered);
        var page = await player.GetStringAsync("/Game?code=TEST1234");
        Assert.DoesNotContain("id=\"claim\"", page);
        Assert.Contains("<details class=\"participation-details\" id=\"inspect-details\">", page);
        Assert.Contains("<details class=\"participation-details\" id=\"participation-details\">", page);
        var boardNumbers = Regex.Matches(page, "data-number=\"([0-9]+)\"")
            .Select(match => int.Parse(match.Groups[1].Value)).OrderBy(number => number);
        Assert.Equal(Enumerable.Range(1, 75), boardNumbers);
        foreach (var role in new[] { "host", "player" })
        {
            Assert.Contains($"id=\"recovery-content-{role}\" hidden", page);
            Assert.Contains($"id=\"toggle-recovery-{role}\" type=\"button\" aria-expanded=\"false\"", page);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await player.GetAsync("/App_Data/bingo.db")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await player.GetAsync("/app_data/bingo.db-wal")).StatusCode);
        using var noCsrf = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.BadRequest, (await noCsrf.PostAsync("/api/games", null)).StatusCode);
        var create = await host.PostAsync("/api/games", null);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var credential = (await create.Content.ReadFromJsonAsync<JsonElement>());
        var code = credential.GetProperty("code").GetString()!;
        var hostToken = credential.GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await player.PostAsync($"/api/games/{code}/draw", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await player.PostAsJsonAsync($"/api/games/{code}/join", new { name = "" })).StatusCode);
        var join = await player.PostAsJsonAsync($"/api/games/{code}/join", new { name = "María" });
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);
        var playerToken = (await join.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var state = await player.GetFromJsonAsync<JsonElement>($"/api/games/{code}");
        var card = state.GetProperty("player").GetProperty("card").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        var participationCode = state.GetProperty("player").GetProperty("participationCode").GetString()!;
        Assert.Matches("^[0-9A-F]{32}$", participationCode);
        var cardPath = $"/api/games/{code}/players/{participationCode}/card";
        Assert.Equal(HttpStatusCode.Forbidden, (await player.GetAsync(cardPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noCsrf.GetAsync(cardPath)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.GetAsync($"/api/games/{code}/players/invalid/card")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync($"/api/games/{code}/players/{Guid.NewGuid():N}/card")).StatusCode);
        var inspected = await host.GetFromJsonAsync<JsonElement>(cardPath);
        Assert.Equal("María", inspected.GetProperty("name").GetString());
        Assert.Equal(card, inspected.GetProperty("card").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Empty(inspected.GetProperty("draws").EnumerateArray());
        Assert.False(inspected.TryGetProperty("token", out _));
        var otherGame = await host.PostAsync("/api/games", null);
        var otherCode = (await otherGame.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync($"/api/games/{otherCode}/players/{participationCode}/card")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await player.PostAsync($"/api/games/{code}/claim", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recovered.PostAsJsonAsync($"/api/games/{code}/recover",
            new { role = "player", token = playerToken })).StatusCode);
        var recoveredState = await recovered.GetFromJsonAsync<JsonElement>($"/api/games/{code}");
        Assert.Equal(card, recoveredState.GetProperty("player").GetProperty("card").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Equal(participationCode, recoveredState.GetProperty("player").GetProperty("participationCode").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await recovered.PostAsJsonAsync($"/api/games/{code}/recover",
            new { role = "host", token = playerToken })).StatusCode);
        var publicState = await host.GetFromJsonAsync<JsonElement>($"/api/games/{code}");
        Assert.Equal(JsonValueKind.Null, publicState.GetProperty("player").ValueKind);
        var draws = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.PostAsync($"/api/games/{code}/draw", null)).StatusCode);
            state = await player.GetFromJsonAsync<JsonElement>($"/api/games/{code}");
            draws = state.GetProperty("draws").EnumerateArray().Select(x => x.GetInt32()).ToList();
            Assert.Equal(draws.Count, draws.Distinct().Count());
        }
        inspected = await host.GetFromJsonAsync<JsonElement>(cardPath);
        Assert.Equal(draws, inspected.GetProperty("draws").EnumerateArray().Select(x => x.GetInt32()));
        state = await player.GetFromJsonAsync<JsonElement>($"/api/games/{code}");
        Assert.False(state.GetProperty("ended").GetBoolean());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("winner").ValueKind);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BingoDbContext>();
            var legacyGame = await db.Games.SingleAsync(g => g.Code == code);
            legacyGame.WinnerId = Guid.ParseExact(participationCode, "N");
            await db.SaveChangesAsync();
        }
        state = await player.GetFromJsonAsync<JsonElement>($"/api/games/{code}");
        Assert.True(state.GetProperty("ended").GetBoolean());
        Assert.Equal("María", state.GetProperty("winner").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await host.PostAsync($"/api/games/{code}/draw", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recovered.PostAsJsonAsync($"/api/games/{code}/recover",
            new { role = "host", token = hostToken })).StatusCode);
    }

    private static async Task Prepare(HttpClient client)
    {
        var html = await client.GetStringAsync("/");
        var match = Regex.Match(html, "name=\"csrf-token\" content=\"([^\"]+)\"");
        Assert.True(match.Success);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", WebUtility.HtmlDecode(match.Groups[1].Value));
    }
}
