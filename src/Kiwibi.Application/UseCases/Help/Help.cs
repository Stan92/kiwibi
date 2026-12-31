using System.Reflection;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Push;
using Kiwibi.Application.Support;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Help;

public sealed record HelpThreadRow(
    Guid Id, HelpSubject Subject, string? DeviceName, HelpState State, DateTimeOffset CreatedAt, DateTimeOffset LastAt, string Excerpt);

public sealed record HelpMessageView(Guid Id, DateTimeOffset At, bool FromSupport, string AuthorName, string Text, bool Image);

public sealed record HelpThreadView(
    Guid Id, HelpSubject Subject, string? DeviceId, string? DeviceName, HelpState State, DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt, HelpContext Context, List<HelpMessageView> Messages);

/// <summary>Le canal où l'administration apprend qu'une demande attend une réponse : l'identifiant de la demande.</summary>
public static class HelpSignals
{
    public const string Channel = "kiwibi_help";
}

/// <summary>Ce que Kiwibi sait au moment d'une demande d'aide, en français pour l'équipe Kiwibi.</summary>
public sealed class HelpContexts(KiwibiDbContext db, CurrentAccount current, OfflineDiagnoser offline)
{
    /// <summary>La version de Kiwibi : « 1.0.0+5a3512f », le début du commit suffit à la retrouver.</summary>
    public static readonly string App = Version(typeof(HelpContexts).Assembly);

    public const int MaxPage = 200;

    /// <summary>Null si l'appareil n'existe pas, ou que la personne ne le voit pas.</summary>
    public async Task<HelpContext?> ForAsync(string? deviceId, string? browser, string? page, string language, CancellationToken stop)
    {
        HelpDeviceContext? device = null;
        if (deviceId is not null)
        {
            var found = await db.Devices.AsNoTracking().Where(d => d.Id == deviceId).Select(d => new
            {
                d.Id, Model = d.Contract == null ? null : d.Contract.Model, d.Category, d.Version, d.Sdk, d.Online,
                d.LastSeenAt, d.WifiSignal,
            }).SingleOrDefaultAsync(stop);
            if (found is null) return null;
            var why = (await offline.ForAsync([found.Id], stop)).GetValueOrDefault(found.Id);
            device = new HelpDeviceContext(
                found.Id, found.Model, found.Category, found.Version, found.Sdk, found.Online, found.LastSeenAt,
                why?.Name.In("fr"), why?.CardError?.In("fr"), why?.CardErrorCount, why?.Wifi ?? found.WifiSignal);
        }
        return new HelpContext(App, browser, language, Page(page), current.Role.ToString(), device);
    }

    /// <summary>Le chemin seul : ce qui suit « ? » ou « # » peut porter un code ou un jeton.</summary>
    private static string? Page(string? page)
    {
        var path = page?.Split('?', '#')[0].Trim();
        return string.IsNullOrEmpty(path) || !path.StartsWith('/') ? null : path.Length > MaxPage ? path[..MaxPage] : path;
    }

    private static string Version(Assembly assembly)
    {
        var full = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        var plus = full.IndexOf('+');
        return plus > 0 && full.Length > plus + 8 ? full[..(plus + 8)] : full;
    }
}

/// <summary>Ce qui sera joint à une demande, montré avant l'envoi.</summary>
public sealed record PreviewHelpContext(string? DeviceId, string? Browser, string? Page, string Language);

public sealed class PreviewHelpContextHandler(HelpContexts contexts) : IQueryHandler<PreviewHelpContext, HelpContext?>
{
    public Task<HelpContext?> HandleAsync(PreviewHelpContext query, CancellationToken stop) =>
        contexts.ForAsync(query.DeviceId, query.Browser, query.Page, query.Language, stop);
}

/// <summary>Les demandes de la personne, les plus récentes d'abord. Chacun ne voit que les siennes.</summary>
public sealed record ListHelpThreads(int Page);

public sealed class ListHelpThreadsHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListHelpThreads, Page<HelpThreadRow>>
{
    public async Task<Page<HelpThreadRow>> HandleAsync(ListHelpThreads query, CancellationToken stop)
    {
        var mine = db.HelpThreads.Where(t => t.AuthorId == current.UserId);
        return await mine.OrderByDescending(t => t.LastAt).ThenByDescending(t => t.Id)
            .Select(t => new HelpThreadRow(
                t.Id, t.Subject, db.Devices.Where(d => d.Id == t.DeviceId).Select(d => d.Name).FirstOrDefault(), t.State,
                t.CreatedAt, t.LastAt,
                t.Messages.OrderByDescending(m => m.At).Select(m => m.Text.Substring(0, 120)).FirstOrDefault() ?? ""))
            .ToPageAsync(await mine.CountAsync(stop), query.Page, stop);
    }
}

public sealed record GetHelpThread(Guid Id);

public sealed class GetHelpThreadHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<GetHelpThread, HelpThreadView?>
{
    public Task<HelpThreadView?> HandleAsync(GetHelpThread query, CancellationToken stop) => HelpThreads.ViewAsync(db, current, query.Id, stop);
}

/// <summary>La capture d'écran d'un message, pour son auteur seulement.</summary>
public sealed record GetHelpImage(Guid MessageId);

public sealed class GetHelpImageHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<GetHelpImage, byte[]?>
{
    public Task<byte[]?> HandleAsync(GetHelpImage query, CancellationToken stop) =>
        db.HelpMessages.Where(m => m.Id == query.MessageId && db.HelpThreads.Any(t => t.Id == m.ThreadId && t.AuthorId == current.UserId))
            .Select(m => m.Image).FirstOrDefaultAsync(stop);
}

/// <summary>
/// Écrire au support. Le contexte est calculé ici, pas reçu du navigateur. Le super administrateur peut ouvrir en même
/// temps l'accès d'assistance pour 24 heures, ce qui redemande son mot de passe comme dans « Mon compte ».
/// </summary>
/// <param name="Image">Un JPEG, déjà réduit par le navigateur.</param>
[AllowedFor(MemberRole.User)]
[NotInSandbox]
public sealed record AskHelp(
    HelpSubject Subject, string? DeviceId, string? Text, byte[]? Image, string? Page, string? Browser, string Language,
    bool Assistance, string? Password);

public sealed class AskHelpHandler(
    KiwibiDbContext db, CurrentAccount current, HelpContexts contexts, TimeProvider clock,
    ICommandHandler<OpenAssistance, AssistanceView> assistance)
    : ICommandHandler<AskHelp, HelpThreadView>
{
    public async Task<Result<HelpThreadView>> HandleAsync(AskHelp command, CancellationToken stop)
    {
        if (!Enum.IsDefined(command.Subject)) return Error.Invalid(T("Choisissez un sujet."));
        if (HelpThreads.Check(command.Text, command.Image) is { } wrong) return wrong;
        var now = clock.GetUtcNow();
        if (await db.HelpThreads.CountAsync(t => t.State != HelpState.Closed, stop) >= HelpThread.MaxOpen)
            return new Error(ErrorKind.Conflict, T($"Votre compte a déjà {HelpThread.MaxOpen} demandes ouvertes : fermez celles qui sont réglées, ou écrivez dans l'une d'elles."));
        if (await HelpThreads.TooManyAsync(db, current, now, stop) is { } busy) return busy;
        var context = await contexts.ForAsync(command.DeviceId, command.Browser, command.Page, command.Language, stop);
        if (context is null) return Error.NotFound;

        if (command.Assistance)
        {
            if (current.Role != MemberRole.SuperAdministrator) return Error.Forbidden;
            if (!await db.SupportGrants.AnyAsync(g => g.ClosedAt == null && g.EndsAt > now, stop))
            {
                var opened = await assistance.HandleAsync(
                    new OpenAssistance(24, "Demande d'aide écrite au support", Photos: false, Changes: false, command.Password), stop);
                if (opened.Error is { } refused) return refused;
            }
        }

        var author = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleAsync(stop);
        var thread = new HelpThread
        {
            AuthorId = current.UserId, AuthorName = author, Subject = command.Subject, DeviceId = command.DeviceId,
            Context = context, State = HelpState.Waiting, CreatedAt = now, LastAt = now,
        };
        thread.Messages.Add(new HelpMessage
        {
            ThreadId = thread.Id, At = now, AuthorName = author, Text = command.Text!.Trim(), Image = command.Image,
        });
        db.HelpThreads.Add(thread);
        await db.SaveChangesAsync(stop);
        await HelpThreads.SignalAsync(db, thread.Id, stop);
        return (await HelpThreads.ViewAsync(db, current, thread.Id, stop))!;
    }
}

/// <summary>Répondre dans sa demande. Une demande fermée se rouvre : la personne a encore besoin d'aide.</summary>
[AllowedFor(MemberRole.User)]
public sealed record WriteHelp(Guid Id, string? Text, byte[]? Image);

public sealed class WriteHelpHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<WriteHelp, HelpThreadView>
{
    public async Task<Result<HelpThreadView>> HandleAsync(WriteHelp command, CancellationToken stop)
    {
        if (HelpThreads.Check(command.Text, command.Image) is { } wrong) return wrong;
        var thread = await db.HelpThreads.SingleOrDefaultAsync(t => t.Id == command.Id && t.AuthorId == current.UserId, stop);
        if (thread is null) return Error.NotFound;
        var now = clock.GetUtcNow();
        if (await HelpThreads.TooManyAsync(db, current, now, stop) is { } busy) return busy;
        if (thread.State == HelpState.Closed
            && await db.HelpThreads.CountAsync(t => t.State != HelpState.Closed, stop) >= HelpThread.MaxOpen)
            return new Error(ErrorKind.Conflict, T($"Votre compte a déjà {HelpThread.MaxOpen} demandes ouvertes : fermez celles qui sont réglées."));

        var author = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleAsync(stop);
        db.HelpMessages.Add(new HelpMessage
        {
            ThreadId = thread.Id, At = now, AuthorName = author, Text = command.Text!.Trim(), Image = command.Image,
        });
        (thread.State, thread.LastAt, thread.ClosedAt) = (HelpState.Waiting, now, null);
        await db.SaveChangesAsync(stop);
        await HelpThreads.SignalAsync(db, thread.Id, stop);
        return (await HelpThreads.ViewAsync(db, current, thread.Id, stop))!;
    }
}

/// <summary>La personne dit que c'est réglé.</summary>
[AllowedFor(MemberRole.User)]
public sealed record CloseHelp(Guid Id);

public sealed class CloseHelpHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<CloseHelp, HelpThreadView>
{
    public async Task<Result<HelpThreadView>> HandleAsync(CloseHelp command, CancellationToken stop)
    {
        var thread = await db.HelpThreads.SingleOrDefaultAsync(t => t.Id == command.Id && t.AuthorId == current.UserId, stop);
        if (thread is null) return Error.NotFound;
        if (thread.State != HelpState.Closed)
        {
            (thread.State, thread.ClosedAt) = (HelpState.Closed, clock.GetUtcNow());
            await db.SaveChangesAsync(stop);
        }
        return (await HelpThreads.ViewAsync(db, current, thread.Id, stop))!;
    }
}

public static class HelpThreads
{
    /// <summary>Messages d'une même personne en une heure, demandes comprises.</summary>
    public const int MaxPerHour = 10;

    public static Error? Check(string? text, byte[]? image)
    {
        var trimmed = text?.Trim() ?? "";
        if (trimmed.Length == 0) return Error.Invalid(T("Écrivez votre message."));
        if (trimmed.Length > HelpThread.MaxText) return Error.Invalid(T($"Le message tient en {HelpThread.MaxText} caractères au plus."));
        if (image is not null && (image.Length > HelpMessage.MaxImage || !DeviceMessages.IsJpeg(image)))
            return Error.Invalid(T("Cette image ne convient pas : choisissez une capture d'écran."));
        return null;
    }

    public static async Task<Error?> TooManyAsync(KiwibiDbContext db, CurrentAccount current, DateTimeOffset now, CancellationToken stop)
    {
        var since = now.AddHours(-1);
        var count = await db.HelpMessages.CountAsync(m => !m.FromSupport && m.At > since
            && db.HelpThreads.Any(t => t.Id == m.ThreadId && t.AuthorId == current.UserId), stop);
        return count >= MaxPerHour
            ? new Error(ErrorKind.TooManyAttempts, T("Vous avez écrit beaucoup de messages en une heure : réessayez un peu plus tard."))
            : null;
    }

    /// <summary>L'administration prévient les collaborateurs. Après la sauvegarde : le signal n'annonce que ce qui est écrit.</summary>
    public static Task SignalAsync(KiwibiDbContext db, Guid thread, CancellationToken stop) =>
        DatabaseSignals.SendAsync(db.Database, HelpSignals.Channel, [thread.ToString()], stop);

    public static async Task<HelpThreadView?> ViewAsync(KiwibiDbContext db, CurrentAccount current, Guid id, CancellationToken stop)
    {
        var thread = await db.HelpThreads.AsNoTracking().Where(t => t.Id == id && t.AuthorId == current.UserId)
            .Select(t => new
            {
                t.Id, t.Subject, t.DeviceId, Device = db.Devices.Where(d => d.Id == t.DeviceId).Select(d => d.Name).FirstOrDefault(),
                t.State, t.CreatedAt, t.ClosedAt, t.Context,
                Messages = t.Messages.OrderBy(m => m.At)
                    .Select(m => new HelpMessageView(m.Id, m.At, m.FromSupport, m.AuthorName, m.Text, m.Image != null)).ToList(),
            })
            .SingleOrDefaultAsync(stop);
        return thread is null ? null : new HelpThreadView(
            thread.Id, thread.Subject, thread.DeviceId, thread.Device, thread.State, thread.CreatedAt, thread.ClosedAt,
            thread.Context, thread.Messages);
    }
}

/// <summary>
/// Ce que l'équipe Kiwibi fait d'une demande, exécuté par <see cref="SupportDesk"/> dans le compte du client : la
/// réponse s'ajoute au fil et part par e-mail et sur le téléphone de son auteur, qui l'attend.
/// </summary>
public sealed class HelpAnswers(
    KiwibiDbContext db, TimeProvider clock, IPushSender pushes, IPersonNotifier live, Mails.AccountMails? mails = null)
{
    /// <summary>Null si c'est fait ; sinon, pourquoi c'est refusé, pour le collaborateur.</summary>
    public async Task<string?> HandleAsync(SupportRequest request, CancellationToken stop)
    {
        var thread = await db.HelpThreads.SingleOrDefaultAsync(t => t.Id == request.ThreadId, stop);
        if (thread is null) return "Cette demande n'existe plus.";
        var now = clock.GetUtcNow();
        if (request.Kind == SupportKind.HelpClose)
        {
            if (thread.State == HelpState.Closed) return "Cette demande est déjà fermée.";
            (thread.State, thread.ClosedAt) = (HelpState.Closed, now);
            await db.SaveChangesAsync(stop);
            await live.NotifyAsync(thread.AuthorId, "help", thread.Id.ToString(), stop);
            return null;
        }

        var text = request.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return "La réponse est vide.";
        var by = string.IsNullOrWhiteSpace(request.OperatorName) ? "L'équipe Kiwibi" : request.OperatorName;
        db.HelpMessages.Add(new HelpMessage { AccountId = thread.AccountId, ThreadId = thread.Id, At = now, FromSupport = true, AuthorName = by, Text = text });
        // Répondre rouvre une demande fermée : le client doit pouvoir lire et répondre.
        (thread.State, thread.LastAt, thread.ClosedAt) = (HelpState.Answered, now, null);
        await db.SaveChangesAsync(stop);

        await live.NotifyAsync(thread.AuthorId, "help", thread.Id.ToString(), stop);
        if (await db.Users.SingleOrDefaultAsync(u => u.Id == thread.AuthorId, stop) is { } author)
        {
            mails?.HelpAnswered(author, by, text, thread.Id);
            await pushes.SendAsync(author.Id, new PushNote(
                T($"Réponse de {by}, de l'équipe Kiwibi").In(author.Language), text.Length > 140 ? text[..140] + "…" : text,
                $"/support/{thread.Id}", $"help-{thread.Id}"), stop);
        }
        return null;
    }
}
