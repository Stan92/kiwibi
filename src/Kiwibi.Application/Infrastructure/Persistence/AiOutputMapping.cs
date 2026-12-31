using Kiwibi.Application.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kiwibi.Application.Infrastructure.Persistence;

/// <summary>Les colonnes des fichiers et e-mails de Kiwa, les mêmes dans Kiwibi et dans l'administration.</summary>
public static class AiOutputMapping
{
    public static void Map<T>(EntityTypeBuilder<T> entity) where T : AiOutputRecord
    {
        entity.Property(o => o.Kind).HasConversion<string>().HasMaxLength(10);
        entity.Property(o => o.Name).HasMaxLength(AiOutputRecord.MaxName);
        entity.Property(o => o.SentTo).HasMaxLength(256);
        entity.HasIndex(o => new { o.ConversationId, o.CreatedAt });
        // Pour effacer les fichiers d'un jour, sans lire toute la table.
        entity.HasIndex(o => o.CreatedAt).HasFilter("\"File\" IS NOT NULL");
    }
}
