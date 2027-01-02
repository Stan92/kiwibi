using Kiwibi.Application.Domain;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Infrastructure.Persistence;

/// <summary>Les listes d'appareils compatibles, écrites par l'administration et lues par Kiwibi.</summary>
public static class CompatibleModel
{
    /// <param name="admin">Pour l'administration : la table est à Kiwibi, pas dans ses migrations.</param>
    public static void Map(ModelBuilder builder, bool admin = false) => builder.Entity<CompatibleRelease>(e =>
    {
        e.ToTable("CompatibleReleases", admin ? "public" : null, t => { if (admin) t.ExcludeFromMigrations(); });
        e.Property(r => r.Id).ValueGeneratedNever();
        e.Property(r => r.Version).HasMaxLength(40);
        e.Property(r => r.State).HasConversion<string>().HasMaxLength(10);
        e.Property(r => r.ServedBy).HasMaxLength(256);
        // Une seule en service, une seule à relire.
        e.HasIndex(r => r.State).IsUnique().HasFilter("\"State\" <> 'Former'");
    });
}
