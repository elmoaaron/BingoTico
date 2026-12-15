using BingoTico.Data;
using BingoTico.Hubs;
using BingoTico.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
builder.Services.AddRazorPages();
builder.Services.AddControllers();
builder.Services.AddSignalR();
builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");
builder.Services.AddDbContext<BingoDbContext>(o =>
{
    var directory = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
    Directory.CreateDirectory(directory);
    var connection = new SqliteConnectionStringBuilder
    {
        DataSource = Path.Combine(directory, "bingo.db"),
        ForeignKeys = true
    };
    o.UseSqlite(connection.ToString());
});
builder.Services.AddScoped<BingoService>();
builder.Services.AddSingleton<PlayerPresence>();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("writes", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
});

var app = builder.Build();
var allowHttp = app.Configuration.GetValue<bool>("Bingo:AllowHttp");
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<BingoDbContext>().Database.MigrateAsync();
}
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    if (!allowHttp) app.UseHsts();
}
if (!allowHttp) app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/App_Data", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers().RequireRateLimiting("writes");
app.MapHub<BingoHub>("/bingoHub");
app.MapRazorPages();
app.Run();

public partial class Program { }
