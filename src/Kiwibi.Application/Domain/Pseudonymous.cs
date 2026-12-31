using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Domain;

/// <summary>Une personne que les IA ne connaissent que par son pseudonyme.</summary>
public interface IPseudonymous
{
    string Pseudonym { get; set; }
}

public static class PseudonymStamp
{
    /// <summary>Avant d'enregistrer : un pseudonyme déjà pris est tiré de nouveau. L'index unique garde le reste.</summary>
    public static async Task DrawAsync<T>(DbContext db, char prefix, CancellationToken stop) where T : class, IPseudonymous
    {
        foreach (var added in db.ChangeTracker.Entries<T>().Where(e => e.State == EntityState.Added).Select(e => e.Entity))
            while (await db.Set<T>().AnyAsync(p => p.Pseudonym == added.Pseudonym, stop))
                added.Pseudonym = Pseudonyms.New(prefix);
    }

    /// <summary>Pour une migration : un pseudonyme à chaque personne déjà là, tiré de nouveau s'il est pris.</summary>
    public static string FillSql(string table, char prefix) => $$"""
        ALTER TABLE {{table}} ALTER COLUMN "Pseudonym" DROP DEFAULT;
        DO $$
        DECLARE person record; drawn text;
        BEGIN
            FOR person IN SELECT "Id" FROM {{table}} LOOP
                LOOP
                    drawn := '{{prefix}}-' || (SELECT string_agg(substr('{{Pseudonyms.Alphabet}}', 1 + floor(random() * {{Pseudonyms.Alphabet.Length}})::int, 1), '')
                                          FROM generate_series(1, {{Pseudonyms.Length}}));
                    EXIT WHEN NOT EXISTS (SELECT 1 FROM {{table}} WHERE "Pseudonym" = drawn);
                END LOOP;
                UPDATE {{table}} SET "Pseudonym" = drawn WHERE "Id" = person."Id";
            END LOOP;
        END $$;
        """;
}
