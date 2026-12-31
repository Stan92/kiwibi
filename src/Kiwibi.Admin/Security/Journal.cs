using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;

namespace Kiwibi.Admin.Security;

/// <summary>Écrit au journal des exploitants. La ligne part avec le prochain enregistrement de la base.</summary>
public sealed class Journal(AdminDbContext db, TimeProvider clock)
{
    public const string Server = "serveur";

    public void Note(Guid? operatorId, string who, string kind, Visitor? visitor = null, string? target = null, string? detail = null) =>
        db.Actions.Add(new OperatorAction
        {
            At = clock.GetUtcNow(), OperatorId = operatorId, Operator = Short(who, 256)!, Kind = kind,
            Target = Short(target, 200), Detail = Short(detail, 2000), Address = visitor?.Address,
        });

    public void Note(CurrentOperator current, string kind, Visitor? visitor = null, string? target = null, string? detail = null) =>
        Note(current.Id, current.Email, kind, visitor, target, detail);

    private static string? Short(string? text, int max) => text?.Length > max ? text[..max] : text;
}
