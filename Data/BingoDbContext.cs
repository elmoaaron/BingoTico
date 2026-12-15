using Microsoft.EntityFrameworkCore;

namespace BingoTico.Data;

public sealed class BingoDbContext(DbContextOptions<BingoDbContext> options) : DbContext(options)
{
    public DbSet<Game> Games => Set<Game>();
    public DbSet<Player> Players => Set<Player>();
    public DbSet<Draw> Draws => Set<Draw>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Game>().Property(x => x.Code).HasMaxLength(8);
        model.Entity<Game>().Property(x => x.HostTokenHash).HasMaxLength(64);
        model.Entity<Game>().HasIndex(x => x.Code).IsUnique();
        model.Entity<Game>().Property(x => x.Revision).IsConcurrencyToken();
        model.Entity<Player>().Property(x => x.Name).HasMaxLength(60);
        model.Entity<Player>().Property(x => x.TokenHash).HasMaxLength(64);
        model.Entity<Player>().Property(x => x.Card).HasMaxLength(100);
        model.Entity<Player>().HasIndex(x => new { x.GameId, x.Card }).IsUnique();
        model.Entity<Draw>().HasIndex(x => new { x.GameId, x.Number }).IsUnique();
        model.Entity<Draw>().HasIndex(x => new { x.GameId, x.Position }).IsUnique();
    }
}

public sealed class Game
{
    public Guid Id { get; set; }
    public required string Code { get; set; }
    public required string HostTokenHash { get; set; }
    public int Revision { get; set; }
    public DateTime CreatedUtc { get; set; }
    public Guid? WinnerId { get; set; }
    public List<Player> Players { get; set; } = [];
    public List<Draw> Draws { get; set; } = [];
}

public sealed class Player
{
    public Guid Id { get; set; }
    public Guid GameId { get; set; }
    public required string Name { get; set; }
    public required string TokenHash { get; set; }
    public required string Card { get; set; }
}

public sealed class Draw
{
    public int Id { get; set; }
    public Guid GameId { get; set; }
    public int Number { get; set; }
    public int Position { get; set; }
}
