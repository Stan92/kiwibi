using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Kiwibi.Sandbox.Persistence;

/// <summary>
/// Un espace ouvert : l'adresse de son visiteur, et le compte que Kiwibi a créé pour lui. Les clés de ses cartes ne sont
/// gardées nulle part : elles se tirent du secret commun avec Kiwibi (<see cref="Kiwibi.Core.Accounts.DemoCards"/>).
/// </summary>
public sealed class Space
{
    /// <summary>L'identifiant du compte dans Kiwibi.</summary>
    public Guid Id { get; set; }
    /// <summary>En minuscules. Une adresse n'a qu'un espace ouvert à la fois.</summary>
    public required string Email { get; set; }
    /// <summary>« fr » ou « en » : celle de la page quand l'espace a été ouvert.</summary>
    public required string Language { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Quand Kiwibi a reçu son contenu de départ (règles, scénario…) ; null tant que ses cartes ne sont pas décrites.</summary>
    public DateTimeOffset? SeededAt { get; set; }
}

/// <summary>
/// La base, vue par le bac à sable : son seul schéma, « sandbox », qu'il met à jour lui-même au démarrage. Son rôle ne
/// lit rien d'autre (migration SandboxAccess de Kiwibi.Cloud).
/// </summary>
public sealed class SandboxDbContext(DbContextOptions<SandboxDbContext> options) : DbContext(options)
{
    public const string Schema = "sandbox";

    public DbSet<Space> Spaces => Set<Space>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.Entity<Space>(e =>
        {
            e.ToTable("Spaces");
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.Email).HasMaxLength(256);
            e.Property(s => s.Language).HasMaxLength(5);
            e.HasIndex(s => s.Email).IsUnique();
            e.HasIndex(s => s.ExpiresAt);
        });
    }

    /// <summary>L'historique de ses migrations, à part de ceux de Kiwibi.Cloud et de l'administration.</summary>
    public static void Options(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable("__EFMigrationsHistory", Schema);
}

/// <summary>Pour « dotnet ef migrations add » : aucune base n'est jointe.</summary>
public sealed class SandboxDbContextFactory : IDesignTimeDbContextFactory<SandboxDbContext>
{
    public SandboxDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<SandboxDbContext>()
        .UseNpgsql("Host=127.0.0.1;Database=kiwibi;Username=kiwibi_sandbox", SandboxDbContext.Options).Options);
}
