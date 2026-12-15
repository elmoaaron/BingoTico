using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BingoTico.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Tests;

public class HttpDeploymentTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HttpModeControlsRedirectAndHsts(bool allowHttp)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var app = MakeApp(connection, allowHttp ? true : null, false);
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://example.test"),
            AllowAutoRedirect = false
        });
        var response = await client.GetAsync("/");
        if (allowHttp)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Strict-Transport-Security"));
        }
        else
        {
            Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
            Assert.Equal("https://example.test:8003/", response.Headers.Location!.ToString());
        }
        using var https = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://example.test"),
            AllowAutoRedirect = false
        });
        var secureResponse = await https.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, secureResponse.StatusCode);
        Assert.Equal(!allowHttp, secureResponse.Headers.Contains("Strict-Transport-Security"));
        if (!allowHttp)
        {
            var html = await secureResponse.Content.ReadAsStringAsync();
            var csrf = Regex.Match(html, "name=\"csrf-token\" content=\"([^\"]+)\"");
            Assert.True(csrf.Success);
            https.DefaultRequestHeaders.Add("X-CSRF-TOKEN", WebUtility.HtmlDecode(csrf.Groups[1].Value));
            var create = await https.PostAsync("/api/games", null);
            Assert.Equal(HttpStatusCode.OK, create.StatusCode);
            Assert.Contains("; secure", string.Join(";", create.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ConnectedCardsArePrivateAndTrackMultipleConnections()
    {
        await using var db = new SqliteConnection("Data Source=:memory:");
        await db.OpenAsync();
        await using var app = MakeApp(db, true, true);
        using var host = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://example.test/BingoTico/") });
        using var player = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://example.test/BingoTico/") });
        using var spectator = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://example.test/BingoTico/") });
        await Prepare(host); await Prepare(player); await Prepare(spectator);
        var created = await (await host.PostAsync("api/games", null)).Content.ReadFromJsonAsync<JsonElement>();
        var code = created.GetProperty("code").GetString()!;
        var join = await player.PostAsJsonAsync($"api/games/{code}/join", new { name = "María" });
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);
        var playerCookie = join.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        var playerState = await player.GetFromJsonAsync<JsonElement>($"api/games/{code}");
        var playerCode = playerState.GetProperty("player").GetProperty("participationCode").GetString();
        Assert.Equal(JsonValueKind.Null, playerState.GetProperty("connectedPlayers").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await spectator.GetFromJsonAsync<JsonElement>($"api/games/{code}")).GetProperty("connectedPlayers").ValueKind);

        async Task<JsonElement> Connected() => (await host.GetFromJsonAsync<JsonElement>($"api/games/{code}")).GetProperty("connectedPlayers");
        async Task WaitCount(int expected)
        {
            for (var i = 0; i < 100; i++)
            {
                if ((await Connected()).GetArrayLength() == expected) return;
                await Task.Delay(50);
            }
            Assert.Equal(expected, (await Connected()).GetArrayLength());
        }
        HubConnection MakeHub(string? cookie) => new HubConnectionBuilder()
            .WithUrl("http://example.test/BingoTico/bingoHub", options =>
            {
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
                if (cookie is not null) options.Headers["Cookie"] = cookie;
            }).Build();

        await using var observer = MakeHub(null);
        await observer.StartAsync(); await observer.InvokeAsync("JoinGame", code);
        await observer.InvokeAsync("RegisterPlayer", code);
        Assert.Equal(0, (await Connected()).GetArrayLength());
        await using var inspection = MakeHub(playerCookie);
        await inspection.StartAsync(); await inspection.InvokeAsync("JoinGame", code);
        Assert.Equal(0, (await Connected()).GetArrayLength());
        await using var first = MakeHub(playerCookie);
        await first.StartAsync(); await first.InvokeAsync("JoinGame", code); await first.InvokeAsync("RegisterPlayer", code);
        await WaitCount(1);
        var entry = (await Connected())[0];
        Assert.Equal("María", entry.GetProperty("name").GetString());
        Assert.Equal(playerCode, entry.GetProperty("participationCode").GetString());
        await using var second = MakeHub(playerCookie);
        await second.StartAsync(); await second.InvokeAsync("JoinGame", code); await second.InvokeAsync("RegisterPlayer", code);
        Assert.Equal(1, (await Connected()).GetArrayLength());
        await first.StopAsync();
        Assert.Equal(1, (await Connected()).GetArrayLength());
        await second.StopAsync();
        await WaitCount(0);
        await second.StartAsync(); await second.InvokeAsync("JoinGame", code); await second.InvokeAsync("RegisterPlayer", code);
        await WaitCount(1);
        await second.StopAsync();
        await WaitCount(0);

        var hostJoin = await host.PostAsJsonAsync($"api/games/{code}/join", new { name = "Moderador" });
        Assert.Equal(HttpStatusCode.OK, hostJoin.StatusCode);
        var hostPlayerCookie = hostJoin.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        await using var playingHost = MakeHub(hostPlayerCookie);
        await playingHost.StartAsync(); await playingHost.InvokeAsync("JoinGame", code);
        await playingHost.InvokeAsync("RegisterPlayer", code);
        await WaitCount(1);
        Assert.Equal("Moderador", (await Connected())[0].GetProperty("name").GetString());
        var otherGame = await (await spectator.PostAsync("api/games", null)).Content.ReadFromJsonAsync<JsonElement>();
        var otherCode = otherGame.GetProperty("code").GetString()!;
        await using var otherConnection = MakeHub(playerCookie);
        await otherConnection.StartAsync(); await otherConnection.InvokeAsync("JoinGame", otherCode);
        await otherConnection.InvokeAsync("RegisterPlayer", otherCode);
        Assert.Equal(0, (await spectator.GetFromJsonAsync<JsonElement>($"api/games/{otherCode}")).GetProperty("connectedPlayers").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, (await spectator.GetFromJsonAsync<JsonElement>($"api/games/{code}")).GetProperty("connectedPlayers").ValueKind);
    }

    [Fact]
    public async Task HttpSubapplicationSupportsGameCookiesRecoveryAndSignalR()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var app = MakeApp(connection, true, true);
        using var host = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://example.test/BingoTico/"),
            AllowAutoRedirect = false
        });
        using var player = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://example.test/BingoTico/"),
            AllowAutoRedirect = false
        });
        await Prepare(host);
        await Prepare(player);
        var create = await host.PostAsync("api/games", null);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var credential = await create.Content.ReadFromJsonAsync<JsonElement>();
        var code = credential.GetProperty("code").GetString()!;
        var hostCookie = string.Join(";", create.Headers.GetValues("Set-Cookie"));
        Assert.Contains("path=/BingoTico", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("; secure", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", hostCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", hostCookie, StringComparison.OrdinalIgnoreCase);
        var joined = await player.PostAsJsonAsync($"api/games/{code}/join", new { name = "Prueba" });
        Assert.Equal(HttpStatusCode.OK, joined.StatusCode);
        var playerToken = (await joined.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var state = await player.GetFromJsonAsync<JsonElement>($"api/games/{code}");
        Assert.Equal("Prueba", state.GetProperty("player").GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await host.PostAsync($"api/games/{code}/draw", null)).StatusCode);
        using var recovered = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://example.test/BingoTico/")
        });
        await Prepare(recovered);
        Assert.Equal(HttpStatusCode.OK, (await recovered.PostAsJsonAsync($"api/games/{code}/recover",
            new { role = "player", token = playerToken })).StatusCode);
        Assert.Equal("Prueba", (await recovered.GetFromJsonAsync<JsonElement>($"api/games/{code}"))
            .GetProperty("player").GetProperty("name").GetString());
        var negotiation = await host.PostAsync("bingoHub/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.OK, negotiation.StatusCode);
        var payload = await negotiation.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(payload.TryGetProperty("connectionToken", out _));
        await using var hub = new HubConnectionBuilder()
            .WithUrl("http://example.test/BingoTico/bingoHub", options =>
            {
                options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
            })
            .Build();
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On("GameChanged", () => changed.TrySetResult());
        await hub.StartAsync();
        await hub.InvokeAsync("JoinGame", code);
        Assert.Equal(HttpStatusCode.OK, (await host.PostAsync($"api/games/{code}/draw", null)).StatusCode);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync("App_Data/bingo.db")).StatusCode);
    }

    private static async Task Prepare(HttpClient client)
    {
        var response = await client.GetAsync("");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<base href=\"/BingoTico/\"", html);
        Assert.Contains("/BingoTico/js/app.js", html);
        var match = Regex.Match(html, "name=\"csrf-token\" content=\"([^\"]+)\"");
        Assert.True(match.Success);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", WebUtility.HtmlDecode(match.Groups[1].Value));
    }

    private static WebApplicationFactory<Program> MakeApp(SqliteConnection connection, bool? allowHttp, bool subPath) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("https_port", "8003");
            if (allowHttp.HasValue)
                builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["Bingo:AllowHttp"] = allowHttp.Value.ToString() }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<BingoDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BingoDbContext>>();
                services.AddDbContext<BingoDbContext>(o => o.UseSqlite(connection));
            });
            if (subPath) builder.ConfigureTestServices(services =>
                services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, SubPathFilter>());
        });

    private sealed class SubPathFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UsePathBase("/BingoTico");
            next(app);
        };
    }
}
