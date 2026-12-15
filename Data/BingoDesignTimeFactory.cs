using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Data.Sqlite;

namespace BingoTico.Data;

public sealed class BingoDesignTimeFactory : IDesignTimeDbContextFactory<BingoDbContext>
{
    public BingoDbContext CreateDbContext(string[] args)
    {
        var binaryDirectory = Path.GetDirectoryName(typeof(BingoDbContext).Assembly.Location)
            ?? throw new InvalidOperationException("No se pudo determinar el directorio de la aplicación.");
        var path = Path.Combine(binaryDirectory, "App_Data", "bingo.db");
        var connection = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true };
        return new BingoDbContext(new DbContextOptionsBuilder<BingoDbContext>()
            .UseSqlite(connection.ToString()).Options);
    }
}
