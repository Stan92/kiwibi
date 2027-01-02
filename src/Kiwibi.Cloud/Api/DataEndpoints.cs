using Kiwibi.Application;
using Kiwibi.Application.DataAccess;
using Kiwibi.Application.Infrastructure.Files;
using Kiwibi.Application.Web;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Readings;

namespace Kiwibi.Cloud.Api;

/// <summary>Ouvre l'accès en lecture à la clé envoyée, une lecture à la fois. Rien d'autre de Kiwibi ne la reconnaît.</summary>
public sealed class DataFilter(DataDoor door, DataGate gate, DataSession session) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var source = Protection.Source(http.Connection.RemoteIpAddress) ?? "";
        if (!gate.MayTry(source)) return TooMany(http);
        var key = DataDoor.KeyOf(http.Request.Headers.Authorization);
        if ((await door.OpenAsync(key, http.RequestAborted)).Error is { } refused)
        {
            if (refused.Kind != ErrorKind.Unauthorized) return Results.Problem(refused.Message.ToString(), statusCode: StatusCodes.Status403Forbidden);
            // Un tableur commence toujours sans clé : c'est cette réponse qui lui fait la demander.
            if (key is not null) gate.Fail(source);
            http.Response.Headers.WWWAuthenticate = "Basic realm=\"Kiwibi\", charset=\"UTF-8\"";
            return Results.Problem(refused.Message.ToString(), statusCode: StatusCodes.Status401Unauthorized);
        }
        if (await gate.EnterAsync(session.Key, http.RequestAborted) is not { } place) return TooMany(http);
        http.Response.RegisterForDispose(place);   // rendue une fois la réponse envoyée
        http.Response.Headers.CacheControl = "no-store";
        return await next(context);
    }

    private static IResult TooMany(HttpContext http)
    {
        http.Response.Headers.RetryAfter = "60";
        return Results.Problem(T("Trop de demandes à la suite. Réessayez dans une minute.").ToString(), statusCode: StatusCodes.Status429TooManyRequests);
    }
}

/// <summary>L'accès en lecture : les clés, dans Kiwibi ; les trois adresses que lit un tableur.</summary>
public static class DataEndpoints
{
    /// <summary>Aucune adresse n'est marquée pour l'assistance.</summary>
    public static void MapDataKeys(this IEndpointRouteBuilder api)
    {
        api.MapGet("/data-keys", async (IQueryHandler<ListDataKeys, List<DataKeyView>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListDataKeys(), stop) is { } found ? Results.Ok(found) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapPost("/data-keys", async (CreateDataKey r, ICommandHandler<CreateDataKey, DataKeySecretView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(r, stop)).ToHttp());
        api.MapDelete("/data-keys/{id:guid}", async (Guid id, ICommandHandler<DeleteDataKey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteDataKey(id), stop)).ToHttp());
    }

    public static void MapData(this IEndpointRouteBuilder app)
    {
        var data = app.MapGroup("/api/data/v1").AddEndpointFilter<DataFilter>();
        data.MapGet("/devices", (DataReader reader, DataSession session, string? format, string? @decimal) =>
            Send(new Result<IAsyncEnumerable<DeviceRow>>(reader.DevicesAsync(), null), format, @decimal, session));
        data.MapGet("/measures", async (
                DataReader reader, DataSession session, CancellationToken stop, string[]? device, string[]? measure, int? days, string? from, string? to,
                string? detail, string? zone, string? format, string? @decimal) =>
            Enum.TryParse<DataDetail>(detail ?? nameof(DataDetail.Hour), true, out var one) && Enum.IsDefined(one)
                ? Send(await reader.MeasuresAsync(Split(device), Split(measure), days, from, to, one, zone, stop), format, @decimal, session)
                : ((Result<Done>)Error.Invalid(T("« detail » vaut « hour », « day » ou « minute »."))).ToHttp());
        data.MapGet("/faults", (DataReader reader, DataSession session, CancellationToken stop, string? device, int? days, string? from, string? to, string? zone, string? format, string? @decimal) =>
            Send(reader.Faults(device, days, from, to, zone, stop), format, @decimal, session));
    }

    /// <summary>« device=a&amp;device=b » ou « device=a,b ».</summary>
    private static string[] Split(string[]? values) =>
        [.. (values ?? []).SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct()];

    /// <param name="point">« comma » : « 21,5 » en CSV, pour un tableur français.</param>
    private static IResult Send<TRow>(Result<IAsyncEnumerable<TRow>> rows, string? format, string? point, DataSession session) where TRow : class
    {
        if (rows.Value is not { } found) return rows.ToHttp();
        var csv = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
        if (!csv && format is not null && !string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            return ((Result<Done>)Error.Invalid(T("« format » vaut « json » ou « csv »."))).ToHttp();
        var comma = string.Equals(point, "comma", StringComparison.OrdinalIgnoreCase);
        if (!comma && point is not null && !string.Equals(point, "point", StringComparison.OrdinalIgnoreCase))
            return ((Result<Done>)Error.Invalid(T("« decimal » vaut « point » ou « comma »."))).ToHttp();
        return Results.Stream(async output =>
        {
            Language.Current = session.Language;   // écrit après la demande : elle n'y est plus
            await (csv ? CsvRows.WriteAsync(output, found, comma, CancellationToken.None) : JsonRows.ArrayAsync(output, found, CancellationToken.None));
        }, csv ? CsvRows.ContentType : "application/json; charset=utf-8");
    }
}
