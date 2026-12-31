using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Infrastructure.Persistence;

/// <summary>Les questions sans réponse : écrites par Kiwibi, lues et marquées par l'administration.</summary>
public static class UnansweredModel
{
    /// <param name="admin">Pour l'administration : la table est à Kiwibi, pas dans ses migrations.</param>
    public static void Map(ModelBuilder builder, bool admin = false) => builder.Entity<UnansweredQuestion>(e =>
    {
        e.ToTable("UnansweredQuestions", admin ? "public" : null, t => { if (admin) t.ExcludeFromMigrations(); });
        // La date fait partie de la clé parce que PostgreSQL l'exige d'une table découpée par date.
        e.HasKey(q => new { q.Id, q.At });
        e.Property(q => q.Topic).HasConversion<string>().HasMaxLength(20);
        e.Property(q => q.Need).HasMaxLength(UnansweredRules.MaxNeed);
        e.Property(q => q.Language).HasMaxLength(2);
        e.Property(q => q.Source).HasConversion<string>().HasMaxLength(20);
        e.HasIndex(q => new { q.Topic, q.Need });
    });
}
