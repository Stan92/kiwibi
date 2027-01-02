using System.Text.Json;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Kiwibi.Application.Infrastructure.Persistence;

/// <summary>Les tables du catalogue, vues de la même façon par Kiwibi et par son administration.</summary>
public static class CatalogModel
{
    /// <param name="admin">
    /// Pour l'administration : les tables sont à Kiwibi (pas dans ses migrations), et un ordre interne ne s'ajoute pas
    /// (la base ne lui donne pas le droit d'écrire cette colonne).
    /// </param>
    public static void Map(ModelBuilder builder, bool admin = false)
    {
        builder.Entity<Signal>(e =>
        {
            if (admin) e.ToTable("Signals", "public", t => t.ExcludeFromMigrations());
            e.HasKey(s => s.Code);
            e.Property(s => s.Code).HasMaxLength(40);
            e.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(s => s.Name).HasMaxLength(60);
            e.Property(s => s.Unit).HasMaxLength(12);
        });
        builder.Entity<Order>(e =>
        {
            if (admin)
            {
                e.ToTable("Orders", "public", t => t.ExcludeFromMigrations());
                e.Property(o => o.Internal).ValueGeneratedOnAdd();
            }
            e.HasKey(o => o.Code);
            e.Ignore(o => o.Lifetime);
            e.Ignore(o => o.Manual);   // propre aux machines, et à leur contrat
            e.Ignore(o => o.Unassisted);
            e.Property(o => o.Code).HasMaxLength(40);
            e.Property(o => o.Name).HasMaxLength(60);
            e.Property(o => o.Warning).HasMaxLength(200);
            e.Property(o => o.Group).HasMaxLength(40);
            e.Property(o => o.Parameters).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<OrderParameter[]>(text, JsonSerializerOptions.Web)!,
                new ValueComparer<OrderParameter[]>((a, b) => a!.SequenceEqual(b!), v => v.Length, v => v));
        });
        builder.Entity<Kiwibi.Application.Domain.CatalogName>(e =>
        {
            if (admin) e.ToTable("CatalogNames", "public", t => t.ExcludeFromMigrations());
            e.HasKey(n => new { n.Key, n.Language });
            e.Property(n => n.Key).HasMaxLength(200);
            e.Property(n => n.Language).HasMaxLength(5);
            e.Property(n => n.Text).HasMaxLength(200);
        });
    }
}
