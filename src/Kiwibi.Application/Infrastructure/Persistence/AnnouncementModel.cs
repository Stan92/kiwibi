using Kiwibi.Core.Announcements;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Infrastructure.Persistence;

/// <summary>La table des annonces, vue de la même façon par Kiwibi et par son administration, qui les écrit.</summary>
public static class AnnouncementModel
{
    /// <param name="admin">Pour l'administration : la table est à Kiwibi, pas dans ses migrations.</param>
    public static void Map(ModelBuilder builder, bool admin = false) => builder.Entity<Announcement>(e =>
    {
        e.ToTable("Announcements", admin ? "public" : null, t => { if (admin) t.ExcludeFromMigrations(); });
        e.HasKey(a => a.Id);
        e.Property(a => a.Kind).HasConversion<string>().HasMaxLength(20);
        e.Property(a => a.Text).HasMaxLength(AnnouncementRules.MaxText);
        e.HasIndex(a => a.EndsAt);
    });
}
