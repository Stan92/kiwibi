using System.Text.Json;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Kiwibi.Core.History;
using Kiwibi.Core.Walls;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Kiwibi.Application.History;

/// <summary>
/// Écrit l'historique des réglages : chaque enregistrement qui crée, modifie, met à la corbeille, restaure ou supprime un
/// réglage du compte y ajoute sa ligne, dans la même transaction. Une seule place, quel que soit le cas d'usage ; seules
/// les écritures en bloc (<c>ExecuteUpdate</c>, <c>ExecuteDelete</c>), qu'il ne voit pas, appellent <see cref="NoteAsync"/>.
/// </summary>
public sealed class SettingTrail(CurrentAccount current, TimeProvider clock) : SaveChangesInterceptor
{
    private sealed record Seen(
        Guid Account, ChangeSubject Subject, ChangeAction Action, string TargetId, string TargetName, Guid[] Places,
        IReadOnlyDictionary<string, object?> Before, IReadOnlyDictionary<string, object?> After, FieldChange[]? Fields = null);

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is KiwibiDbContext db) await WriteAsync(db, cancellationToken);
        return result;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is KiwibiDbContext db) WriteAsync(db, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    /// <summary>
    /// Pour une écriture en bloc, que l'intercepteur ne voit pas : <paramref name="entity"/> est l'état d'avant, lu sans
    /// suivi ; <paramref name="changed"/>, pour une modification, les nouvelles valeurs de ses propriétés. La ligne est
    /// écrite aussitôt.
    /// </summary>
    public Task NoteAsync(KiwibiDbContext db, object entity, ChangeAction action, CancellationToken stop,
        IReadOnlyDictionary<string, object?>? changed = null) =>
        NoteAllAsync(db, [entity], action, stop, changed);

    /// <summary>Comme <see cref="NoteAsync"/>, pour chacun de ces éléments, lus avant l'écriture.</summary>
    public async Task NoteItemsAsync<T>(KiwibiDbContext db, IQueryable<T> items, ChangeAction action, CancellationToken stop) where T : class =>
        await NoteAllAsync(db, await items.AsNoTracking().ToListAsync(stop), action, stop);

    private async Task NoteAllAsync(KiwibiDbContext db, IReadOnlyCollection<object> entities, ChangeAction action, CancellationToken stop,
        IReadOnlyDictionary<string, object?>? changed = null)
    {
        var names = new Names(db, []);
        var seen = new List<Seen>();
        foreach (var entity in entities)
        {
            if (await IdentifyAsync(entity, names, stop) is not { } target) continue;
            var before = ValuesOf(entity, target.Subject);
            var after = action == ChangeAction.Updated && changed is not null
                ? before.Keys.Union(changed.Keys).ToDictionary(k => k, k => changed.TryGetValue(k, out var v) ? v : before[k])
                : before;
            // Un lieu choisi à la place d'un autre (un appareil déplacé) : la ligne se voit des deux.
            Guid[] places = [.. target.Places.Union(SettingHistory.Fields[target.Subject]
                .Where(f => f.Kind == FieldKind.Place).SelectMany(f => f.Properties).Select(p => after.GetValueOrDefault(p)).OfType<Guid>())];
            seen.Add(new Seen(target.Account, target.Subject, action, target.Id, target.Name, places, before, after));
        }
        // Écrit à part du suivi des entités : rien d'autre en attente ne part avec, et un nettoyage qui passe sur tous
        // les comptes écrit les lignes de chacun. Dans la transaction en cours, s'il y en a une.
        foreach (var line in await LinesAsync(db, seen, names, stop))
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "SettingChanges" ("Id", "At", "AccountId", "Subject", "Action", "TargetId", "TargetName", "PlaceIds",
                    "Origin", "AuthorId", "AuthorName", "Fields")
                VALUES ({line.Id}, {line.At}, {line.AccountId}, {line.Subject.ToString()}, {line.Action.ToString()}, {line.TargetId},
                    {line.TargetName}, {line.PlaceIds}, {line.Origin.ToString()}, {line.AuthorId}, {line.AuthorName},
                    CAST({JsonSerializer.Serialize(line.Fields, JsonSerializerOptions.Web)} AS jsonb))
                """, stop);
    }

    /// <summary>Les propriétés suivies d'une entité, lues telles quelles.</summary>
    private static Dictionary<string, object?> ValuesOf(object entity, ChangeSubject subject) =>
        SettingHistory.Fields[subject].SelectMany(f => f.Properties).Distinct()
            .Select(p => (Name: p, Property: entity.GetType().GetProperty(p)))
            .Where(p => p.Property is not null)
            .ToDictionary(p => p.Name, p => p.Property!.GetValue(entity));

    private async Task WriteAsync(KiwibiDbContext db, CancellationToken stop)
    {
        var entries = db.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        if (entries.All(e => e.Entity is SettingChange)) return;
        var names = new Names(db, entries);
        var seen = new List<Seen>();
        foreach (var entry in entries)
            if (await SeeAsync(entry, names, stop) is { } s) seen.Add(s);
        db.SettingChanges.AddRange(await LinesAsync(db, seen, names, stop));
    }

    private async Task<List<SettingChange>> LinesAsync(KiwibiDbContext db, List<Seen> seen, Names names, CancellationToken stop)
    {
        if (seen.Count == 0) return [];
        await names.LoadAsync(seen.SelectMany(s => Mentioned(s)), stop);
        var (origin, authorId, authorName) = await AuthorAsync(db, stop);
        var now = clock.GetUtcNow();
        string? Name(FieldKind kind, string id) => names.Known(kind, id);
        return [.. seen
            .Select(s => s with
            {
                Fields = s.Fields ?? (s.Action is ChangeAction.Deleted or ChangeAction.Trashed or ChangeAction.Restored
                    ? [] : SettingHistory.Compare(s.Subject, s.Before, s.After, Name)),
            })
            // Un rôle et ses lieux permis changés ensemble font une seule ligne ; une personne invitée avec ses lieux aussi.
            .GroupBy(s => (s.Account, s.Subject, s.TargetId))
            .Select(g =>
            {
                var action = g.Select(s => s.Action).FirstOrDefault(a => a != ChangeAction.Updated, ChangeAction.Updated);
                return new SettingChange
                {
                    At = now, AccountId = g.Key.Account, Subject = g.Key.Subject, Action = action, TargetId = g.Key.TargetId,
                    TargetName = Fit(g.First().TargetName), PlaceIds = [.. g.SelectMany(s => s.Places).Distinct()],
                    Origin = origin, AuthorId = authorId, AuthorName = authorName,
                    Fields = action == ChangeAction.Deleted ? [] : [.. g.SelectMany(s => s.Fields!)],
                };
            })
            .Where(c => c.Action != ChangeAction.Updated || c.Fields.Length > 0)];
    }

    private sealed record Target(Guid Account, ChangeSubject Subject, string Id, string Name, Guid[] Places);

    /// <summary>Ce qu'est cette entrée pour l'historique ; null si elle n'en est pas un réglage.</summary>
    private static async Task<Seen?> SeeAsync(EntityEntry entry, Names names, CancellationToken stop)
    {
        var action = ActionOf(entry);
        switch (entry.Entity)
        {
            case PlaceAccess pa when entry.State is EntityState.Added or EntityState.Deleted:
                var place = await names.PlaceAsync(pa.PlaceId, stop);
                return new Seen(pa.AccountId, ChangeSubject.Member, ChangeAction.Updated, pa.UserId.ToString(), await names.UserAsync(pa.UserId, stop),
                    [pa.PlaceId], Empty, Empty,
                    [entry.State == EntityState.Added ? new FieldChange("place", null, place) : new FieldChange("place", place, null)]);
            case PlaceAccess:
            case Account when entry.State != EntityState.Modified:
            case AiKey when entry.State == EntityState.Modified:
            case PlaceMode when entry.State == EntityState.Deleted:
            case Machine when entry.State != EntityState.Modified:   // son appareil est déjà noté
                return null;
            // Réglés pour la première fois, les modes ne créent pas le lieu.
            case PlaceMode:
                action = ChangeAction.Updated;
                break;
            case SupportGrant g when entry.State == EntityState.Modified
                && entry.Property(nameof(SupportGrant.ClosedAt)).OriginalValue is null && g.ClosedAt is not null:
                action = ChangeAction.Deleted;
                break;
            case Pass p when entry.State == EntityState.Modified:
                // Un lien refait n'est pas un réglage ; retiré, l'accès est supprimé pour qui lit l'historique.
                if (entry.Property(nameof(Pass.EndedAt)).OriginalValue is not null || p.EndedAt is null) return null;
                action = ChangeAction.Deleted;
                break;
        }
        if (await IdentifyAsync(entry.Entity, names, stop) is not { } target) return null;
        // Un appareil changé de lieu se voit des administrateurs de l'ancien comme du nouveau.
        if (entry.Entity is Device && entry.State == EntityState.Modified
            && entry.Property(nameof(Device.PlaceId)).OriginalValue is Guid before && !target.Places.Contains(before))
            target = target with { Places = [.. target.Places, before] };
        return Of(entry, target, action);
    }

    /// <summary>Ce qu'une entité est pour l'historique : son sujet, son compte, son nom et ses lieux. Null : pas un réglage.</summary>
    private static async Task<Target?> IdentifyAsync(object entity, Names names, CancellationToken stop) => entity switch
    {
        Account a => new(a.Id, ChangeSubject.Account, a.Id.ToString(), a.Name, []),
        Place p => new(p.AccountId, ChangeSubject.Place, p.Id.ToString(), p.Name, [p.Id]),
        PlaceMode m => new(m.AccountId, ChangeSubject.Place, m.PlaceId.ToString(), await names.PlaceAsync(m.PlaceId, stop), [m.PlaceId]),
        Room r => new(r.AccountId, ChangeSubject.Room, r.Id.ToString(), r.Name, [r.PlaceId]),
        Device d => new(d.AccountId, ChangeSubject.Device, d.Id, d.Name, [d.PlaceId]),
        Machine m => new(m.AccountId, ChangeSubject.Device, m.DeviceId, await names.DeviceAsync(m.DeviceId, stop), await names.PlacesOfAsync(m.DeviceId, stop)),
        Membership m => new(m.AccountId, ChangeSubject.Member, m.UserId.ToString(), await names.UserAsync(m.UserId, stop),
            await names.MemberPlacesAsync(m.AccountId, m.UserId, stop)),
        AlertRule r => new(r.AccountId, ChangeSubject.Rule, r.Id.ToString(), r.Name,
            r.PlaceId is { } place ? [place] : r.DeviceId is { } id ? await names.PlacesOfAsync(id, stop) : []),
        Scenario s => new(s.AccountId, ChangeSubject.Scenario, s.Id.ToString(), s.Name,
            s.PlaceId is { } site ? [site] : await names.PlacesOfAsync(s.DeviceId!, stop)),
        Scene s => new(s.AccountId, ChangeSubject.Scene, s.Id.ToString(), s.Name, [s.PlaceId]),
        // La fin d'une commande à durée limitée n'est pas un réglage : la commande est déjà dans son journal.
        Schedule s when s.Undoes is null => new(s.AccountId, ChangeSubject.Schedule, s.Id.ToString(),
            s.DeviceId is { } device ? await names.DeviceAsync(device, stop)
                : s.SceneId is { } scene ? await names.SceneAsync(scene, stop) : await names.SiteAsync(s.Room!, stop),
            s.DeviceId is { } card ? await names.PlacesOfAsync(card, stop) : [s.PlaceId!.Value]),
        Webhook w => new(w.AccountId, ChangeSubject.Webhook, w.Id.ToString(), w.Name, w.PlaceIds),
        DataKey k => new(k.AccountId, ChangeSubject.DataKey, k.Id.ToString(), k.Name, k.PlaceIds),
        WallScreen w => new(w.AccountId, ChangeSubject.Wall, w.Id.ToString(), w.Name, w.PlaceIds),
        Pass p => new(p.AccountId, ChangeSubject.Pass, p.Id.ToString(), p.Name, [p.PlaceId]),
        Sensor s => new(s.AccountId, ChangeSubject.Sensor, s.Id, s.Name, [s.PlaceId]),
        AiKey k => new(k.AccountId, ChangeSubject.AiKey, k.Provider.ToString(), ProviderName(k.Provider), []),
        AccountAi a => new(a.AccountId, ChangeSubject.OwnAi, a.AccountId.ToString(), OwnAi.Host(a.Url), []),
        SupportGrant g => new(g.AccountId, ChangeSubject.Assistance, g.Id.ToString(), g.Reason ?? "", []),
        _ => null,
    };

    /// <summary>Les lieux et appareils nommés par ses champs, avant et après.</summary>
    private static IEnumerable<(FieldKind Kind, object Id)> Mentioned(Seen seen) =>
        from field in SettingHistory.Fields[seen.Subject]
        where field.Kind is FieldKind.Place or FieldKind.Device or FieldKind.Room or FieldKind.LiveCameras
        from property in field.Properties
        from value in new[] { seen.Before.GetValueOrDefault(property), seen.After.GetValueOrDefault(property) }
        where value is not null
        from mention in value is IEnumerable<WallWidget> widgets
            ? SettingHistory.LiveCameras(widgets).Select(id => (FieldKind.Device, (object)id)) : [(field.Kind, value)]
        select mention;

    public static string ProviderName(AiProvider provider) => provider == AiProvider.OpenAi ? "OpenAI" : "Claude";

    private static readonly IReadOnlyDictionary<string, object?> Empty = new Dictionary<string, object?>();

    private static Seen Of(EntityEntry entry, Target target, ChangeAction action)
    {
        var properties = SettingHistory.Fields[target.Subject].SelectMany(f => f.Properties).ToHashSet();
        var tracked = entry.Properties.Where(p => properties.Contains(p.Metadata.Name)).ToList();
        IReadOnlyDictionary<string, object?> before = entry.State == EntityState.Added ? Empty : tracked.ToDictionary(p => p.Metadata.Name, p => p.OriginalValue);
        IReadOnlyDictionary<string, object?> after = entry.State == EntityState.Deleted ? Empty : tracked.ToDictionary(p => p.Metadata.Name, p => p.CurrentValue);
        return new Seen(target.Account, target.Subject, action, target.Id, target.Name, target.Places, before, after);
    }

    private static ChangeAction ActionOf(EntityEntry entry)
    {
        if (entry.State == EntityState.Added) return ChangeAction.Created;
        if (entry.State == EntityState.Deleted) return ChangeAction.Deleted;
        if (entry.Entity is ITrashable && entry.Property(nameof(ITrashable.DeletedAt)) is { IsModified: true } deleted)
        {
            if (deleted.OriginalValue is null && deleted.CurrentValue is not null) return ChangeAction.Trashed;
            if (deleted.OriginalValue is not null && deleted.CurrentValue is null) return ChangeAction.Restored;
        }
        return ChangeAction.Updated;
    }

    private async Task<(ChangeOrigin Origin, Guid? Id, string? Name)> AuthorAsync(KiwibiDbContext db, CancellationToken stop)
    {
        if (current.Assistance is { } assistance) return (ChangeOrigin.Assistance, current.UserId, assistance.Operator);
        if (current.UserId == Guid.Empty) return (ChangeOrigin.Kiwibi, null, null);
        var name = await db.Users.AsNoTracking().Where(u => u.Id == current.UserId).Select(u => u.DisplayName).FirstOrDefaultAsync(stop);
        return (current.ViaAssistant ? ChangeOrigin.Assistant : ChangeOrigin.Person, current.UserId, name);
    }

    private static string Fit(string text) => text.Length > 200 ? text[..200] : text;

    /// <summary>Les noms des lieux, appareils et personnes : ceux en cours d'enregistrement d'abord, puis la base.</summary>
    private sealed class Names(KiwibiDbContext db, List<EntityEntry> entries)
    {
        private readonly Dictionary<string, string> _places = entries.Select(e => e.Entity).OfType<Place>().ToDictionary(p => p.Id.ToString(), p => p.Name);
        private readonly Dictionary<string, (string Name, Guid Place)> _devices = entries.Select(e => e.Entity).OfType<Device>()
            .ToDictionary(d => d.Id, d => (d.Name, d.PlaceId));
        private readonly Dictionary<Guid, string> _users = [];
        private readonly Dictionary<string, string> _rooms = [];

        /// <summary>Pour <see cref="SettingHistory.Compare"/> : seulement ce qui est déjà connu (chargé par les autres méthodes).</summary>
        public string? Known(FieldKind kind, string id) => kind switch
        {
            FieldKind.Place => _places.GetValueOrDefault(id),
            FieldKind.Room => _rooms.GetValueOrDefault(id),
            FieldKind.Device => _devices.TryGetValue(id, out var d) ? d.Name : null,
            _ => null,
        };

        public async Task LoadAsync(IEnumerable<(FieldKind Kind, object Id)> mentioned, CancellationToken stop)
        {
            foreach (var (kind, id) in mentioned.Distinct().ToList())
                if (kind == FieldKind.Place && id is Guid place) await PlaceAsync(place, stop);
                else if (kind == FieldKind.Device && id is string device) await FindDeviceAsync(device, stop);
                else if (kind == FieldKind.Room && id is Guid room)
                    _rooms[room.ToString()] = await db.Rooms.IgnoreQueryFilters().AsNoTracking().Where(r => r.Id == room).Select(r => r.Name).FirstOrDefaultAsync(stop) ?? "";
        }

        public async Task<string> PlaceAsync(Guid id, CancellationToken stop)
        {
            var key = id.ToString();
            if (!_places.TryGetValue(key, out var name))
                _places[key] = name = await db.Places.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == id).Select(p => p.Name).FirstOrDefaultAsync(stop) ?? "";
            return name;
        }

        /// <summary>La pièce, ou à défaut son lieu.</summary>
        public async Task<string> SiteAsync(RoomTarget target, CancellationToken stop) =>
            (target.RoomId is { } room ? await db.Rooms.IgnoreQueryFilters().AsNoTracking().Where(r => r.Id == room).Select(r => r.Name).FirstOrDefaultAsync(stop) : null)
            ?? await PlaceAsync(target.PlaceId, stop);

        public async Task<string> SceneAsync(Guid id, CancellationToken stop) =>
            await db.Scenes.IgnoreQueryFilters().AsNoTracking().Where(s => s.Id == id).Select(s => s.Name).FirstOrDefaultAsync(stop) ?? "";

        public async Task<string> DeviceAsync(string id, CancellationToken stop) => (await FindDeviceAsync(id, stop))?.Name ?? id;

        public async Task<Guid[]> PlacesOfAsync(string id, CancellationToken stop) => await FindDeviceAsync(id, stop) is { } d ? [d.Place] : [];

        /// <summary>Ses lieux permis : les administrateurs de ces lieux voient ce qui change pour lui.</summary>
        public async Task<Guid[]> MemberPlacesAsync(Guid account, Guid user, CancellationToken stop) =>
            await db.PlaceAccess.IgnoreQueryFilters().AsNoTracking().Where(a => a.AccountId == account && a.UserId == user)
                .Select(a => a.PlaceId).ToArrayAsync(stop);

        public async Task<string> UserAsync(Guid id, CancellationToken stop)
        {
            if (!_users.TryGetValue(id, out var name))
                _users[id] = name = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.DisplayName).FirstOrDefaultAsync(stop) ?? "";
            return name;
        }

        private async Task<(string Name, Guid Place)?> FindDeviceAsync(string id, CancellationToken stop)
        {
            if (_devices.TryGetValue(id, out var known)) return known;
            var found = await db.Devices.IgnoreQueryFilters().AsNoTracking().Where(d => d.Id == id).Select(d => new { d.Name, d.PlaceId }).FirstOrDefaultAsync(stop);
            if (found is null) return null;
            _devices[id] = (found.Name, found.PlaceId);
            await PlaceAsync(found.PlaceId, stop);
            return _devices[id];
        }
    }
}
