using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Kiwibi.Core.Sensors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Intake;

/// <summary>
/// L'autre entrée de la porte, par le web : un message à la fois, ou plusieurs d'un coup. Les mêmes accès, les mêmes limites et le
/// même rangement qu'en MQTT. Elle écoute en clair derrière nginx, qui chiffre : elle ne doit jamais être ouverte sur Internet.
/// </summary>
public sealed class HttpDoor(
    IPEndPoint listen, DoorSettings settings, ISensorAccesses accesses, IRawMessages messages, DoorLimits limits, ILogger<HttpDoor> logger, TimeProvider? clock = null) : IAsyncDisposable
{
    private const string Messages = "/v1/messages";
    private const string Batch = "/v1/batch";
    private const string Keyed = "/v1/k";
    private const int MaxText = 200;
    private const int MaxTopic = 500;

    /// <summary>Lu par une personne, à la qualification : les accents restent des accents.</summary>
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private WebApplication? _app;

    public Uri Address => new(_app!.Urls.Single());

    public async Task StartAsync(CancellationToken stop)
    {
        // Le strict nécessaire : ni réglages lus ailleurs, ni journal des adresses demandées, ni page d'erreur.
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Listen(listen, one => one.Protocols = HttpProtocols.Http1);
            kestrel.Limits.MaxRequestBodySize = settings.MaxBatch;
            kestrel.Limits.MaxRequestHeadersTotalSize = 16 * 1024;
            kestrel.Limits.RequestHeadersTimeout = settings.Hello;
            kestrel.Limits.MaxConcurrentConnections = settings.MaxConnections;
        });
        _app = builder.Build();
        _app.Run(AnswerAsync);
        await _app.StartAsync(stop);
    }

    private async Task AnswerAsync(HttpContext http)
    {
        var (status, body) = (StatusCodes.Status503ServiceUnavailable, (object)new { error = "Try again later." });
        try { (status, body) = await TakeAsync(http); }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested) { return; }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException e) { (status, body) = (e.StatusCode, new { error = "Unreadable request." }); }
        // Rien n'est gardé : il doit renvoyer. La raison reste ici, sans rien de son message.
        catch (Exception e) { logger.LogError(e, "Envoi par le web pas gardé"); }

        if (status is StatusCodes.Status503ServiceUnavailable) http.Response.Headers.RetryAfter = "30";
        // Ouverte dans un navigateur, une adresse avec clé ne doit pas lui faire demander un mot de passe.
        if (status is StatusCodes.Status401Unauthorized && !http.Request.Path.StartsWithSegments(Keyed, StringComparison.Ordinal)) http.Response.Headers.WWWAuthenticate = "Basic realm=\"Kiwibi\"";
        http.Response.StatusCode = status;
        // Le reste d'un envoi refusé n'est pas lu jusqu'au bout.
        if (status >= 400) http.Response.Headers.Connection = "close";
        http.Response.Headers.CacheControl = "no-store";
        http.Response.ContentType = "application/json";
        await http.Response.Body.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(body), http.RequestAborted);
    }

    private async Task<(int, object)> TakeAsync(HttpContext http)
    {
        var path = http.Request.Path;
        var (topic, secret) = ("", (string?)null);
        var batch = path == Batch;
        if (path.StartsWithSegments(Keyed, StringComparison.Ordinal, out var rest))
        {
            var parts = rest.Value!.TrimStart('/').Split('/', 2);
            (secret, topic) = (parts[0], parts.Length > 1 ? parts[1].Trim('/') : "");
        }
        else if (!batch)
        {
            if (!path.StartsWithSegments(Messages, StringComparison.Ordinal, out rest)) return No(StatusCodes.Status404NotFound, "Unknown address. Use /v1/messages or /v1/batch.");
            topic = rest.Value!.Trim('/');
        }
        // Un appareil qui ne sait qu'appeler une adresse y écrit ses valeurs.
        var written = secret is not null && HttpMethods.IsGet(http.Request.Method);
        if (!written && !HttpMethods.IsPost(http.Request.Method)) return No(StatusCodes.Status405MethodNotAllowed, secret is null ? "Use POST." : "Use GET or POST.");
        if (topic.Length > MaxTopic) return No(StatusCodes.Status400BadRequest, $"Address too long: {MaxTopic} characters at most.");

        var given = Credentials(http.Request.Headers.Authorization);
        if (secret is null && given is null) return No(StatusCodes.Status401Unauthorized, "Name and password required.");
        if (secret?.Length is 0 or > MaxText) return No(StatusCodes.Status401Unauthorized, "Unknown key.");
        var from = $"{From(http)} {secret ?? given!.Value.Name}";
        if (limits.Refusals.IsOver(from)) return Wait(http, limits.Refusals, secret is null ? "Too many refusals. Check the name and password." : "Too many refusals. Check the key.");
        var found = secret is null ? await accesses.FindAsync(given!.Value.Name, given.Value.Password, http.RequestAborted) : await accesses.FindByKeyAsync(secret, http.RequestAborted);
        if (found is not { } access)
        {
            limits.Refusals.Add(from);
            return No(StatusCodes.Status401Unauthorized, secret is null ? "Unknown name or password." : "Unknown key.");
        }
        if (access.Home) return No(StatusCodes.Status403Forbidden, "This access is for Zigbee2MQTT, over MQTT only.");

        if (http.Request.Headers.ContentEncoding is [{ Length: > 0 } encoding] && !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase))
            return No(StatusCodes.Status415UnsupportedMediaType, "Compressed content is not accepted.");
        string? number = http.Request.Headers["Idempotency-Key"];
        if (number?.Length > MaxText) return No(StatusCodes.Status400BadRequest, $"Idempotency-Key too long: {MaxText} characters at most.");

        // Compté avant d'être lu : un envoi trop gros ou trop lent compte aussi.
        var rate = batch ? limits.Batches : limits.Rate(access);
        if (!rate.Add(access.Id)) return Wait(http, rate, "Too many requests.");
        var max = batch ? settings.MaxBatch : settings.MaxMessage(access);
        var (content, late) = written ? (Written(http.Request.Query), false) : await ReadAsync(http, max);
        if (late) return No(StatusCodes.Status408RequestTimeout, "Too slow.");
        if (content is null) return No(StatusCodes.Status413PayloadTooLarge, $"Too large: {max / 1024} KB at most.");
        if (content.Length == 0) return No(StatusCodes.Status400BadRequest, written ? "No value. Add some to the address: ?temperature=21.4" : "Empty message.");
        if (batch) return await TakeBatchAsync(access, content, http.RequestAborted);

        var (message, problem) = Prepare(access, new RawMessage(access.Id, "HTTPS", topic, content, _clock.GetUtcNow(), SendNumber: number is "" ? null : number));
        if (message is null) return No(StatusCodes.Status400BadRequest, problem!);
        return (await messages.KeepAsync([message], http.RequestAborted))[0] switch
        {
            KeptAs.Kept => (StatusCodes.Status202Accepted, new { status = "accepted" }),
            KeptAs.Gone => No(StatusCodes.Status401Unauthorized, "This access no longer exists."),
            // « 200 » même quand rien n'est gardé : renvoyé, il le serait pour rien, et retiendrait les suivants.
            var other => (StatusCodes.Status200OK, new { status = Word(other) }),
        };
    }

    private async Task<(int, object)> TakeBatchAsync(SensorAccess access, byte[] content, CancellationToken stop)
    {
        var (taken, rejected) = (new List<RawMessage>(), new List<object>());
        try
        {
            using var json = JsonDocument.Parse(content);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return No(StatusCodes.Status400BadRequest, "A JSON array is expected.");
            if (json.RootElement.GetArrayLength() is var count && (count == 0 || count > settings.MaxBatchMessages))
                return No(count == 0 ? StatusCodes.Status400BadRequest : StatusCodes.Status413PayloadTooLarge, $"1 to {settings.MaxBatchMessages} messages are expected.");
            var now = _clock.GetUtcNow();
            foreach (var (index, one) in json.RootElement.EnumerateArray().Index())
            {
                var (message, problem) = ReadOne(access, one, now);
                if (message is null) rejected.Add(new { index, reason = problem });
                else taken.Add(message);
            }
        }
        catch (JsonException) { return No(StatusCodes.Status400BadRequest, "This is not valid JSON."); }

        if (taken.Count == 0) return (StatusCodes.Status400BadRequest, new { accepted = 0, duplicates = 0, ignored = 0, rejected });
        var kept = await messages.KeepAsync(taken, stop);
        if (kept.Contains(KeptAs.Gone)) return No(StatusCodes.Status401Unauthorized, "This access no longer exists.");
        return (StatusCodes.Status200OK, new
        {
            accepted = kept.Count(k => k == KeptAs.Kept), duplicates = kept.Count(k => k == KeptAs.Already),
            ignored = kept.Count(k => k is KeptAs.Ignored or KeptAs.Full), rejected,
        });
    }

    /// <summary>« ?temp=21.4&amp;hum=48 » devient { "temp": "21.4", "hum": "48" }. Vide si aucune n'a de valeur : l'adresse a été ouverte telle quelle.</summary>
    private static byte[] Written(IQueryCollection values) =>
        values.All(v => v.Value.All(string.IsNullOrWhiteSpace)) ? [] : JsonSerializer.SerializeToUtf8Bytes(values.ToDictionary(v => v.Key, v => v.Value[^1]), Readable);

    /// <summary>Un élément d'un envoi groupé : { "topic", "id", "time", "data" }.</summary>
    private (RawMessage?, string?) ReadOne(SensorAccess access, JsonElement one, DateTimeOffset now)
    {
        if (one.ValueKind != JsonValueKind.Object || !one.TryGetProperty("data", out var data) || data.ValueKind == JsonValueKind.Null) return (null, "\"data\" is missing.");
        if (!TryText(one, "topic", MaxTopic, out var topic)) return (null, $"\"topic\" must be a text of {MaxTopic} characters at most.");
        if (!TryText(one, "id", MaxText, out var id)) return (null, $"\"id\" must be a text or a number of {MaxText} characters at most.");
        if (!TryText(one, "time", MaxText, out var time)) return (null, "\"time\" is not a date.");
        var at = SensorClock.Check(RelayedMessages.ReadTime(time), now);
        if (time is not null && at is null) return (null, $"\"time\" must be a date with its time zone, at most {SensorClock.MaxLate.Days} days ago and not in the future.");
        byte[] payload;
        try { payload = Encoding.UTF8.GetBytes(data.ValueKind == JsonValueKind.String ? data.GetString()! : data.GetRawText()); }
        catch (InvalidOperationException) { return (null, "\"data\" is not readable text."); }
        if (payload.Length == 0) return (null, "\"data\" is empty.");
        if (payload.Length > settings.MaxMessage(access)) return (null, $"\"data\" is too large: {settings.MaxMessage(access) / 1024} KB at most.");
        return Prepare(access, new RawMessage(access.Id, "HTTPS", topic?.Trim('/') ?? "", payload, now, at, id));
    }

    private static bool TryText(JsonElement one, string name, int max, out string? text)
    {
        text = null;
        if (!one.TryGetProperty(name, out var found) || found.ValueKind == JsonValueKind.Null) return true;
        if (found.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)) return false;
        try { text = found.ToString(); }
        catch (InvalidOperationException) { return false; }
        if (text.Length == 0) text = null;
        return text is null || text.Length <= max;
    }

    private static (RawMessage?, string?) Prepare(SensorAccess access, RawMessage raw)
    {
        if (raw.Addressed(access) is not { } message)
            return (null, "Unknown format. ChirpStack (JSON, not Protobuf), The Things Stack and Actility ThingPark X are understood.");
        // Tous ses capteurs se mélangeraient en un seul.
        return !access.Relay && RelayedMessages.Read(raw.Payload).Known
            ? (null, "This comes from a LoRaWAN server. In Kiwibi, choose \"LoRaWAN server\" and use the name and password it gives.") : (message, null);
    }

    private async Task<(byte[]? Content, bool Late)> ReadAsync(HttpContext http, int max)
    {
        if (http.Request.ContentLength > max) return (null, false);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
        wait.CancelAfter(settings.Hello);
        using var content = new MemoryStream((int)(http.Request.ContentLength ?? 0));
        var part = new byte[8192];
        try
        {
            while (await http.Request.Body.ReadAsync(part, wait.Token) is var read and > 0)
            {
                if (content.Length + read > max) return (null, false);
                content.Write(part, 0, read);
            }
        }
        catch (OperationCanceledException) when (!http.RequestAborted.IsCancellationRequested) { return (null, true); }
        // Parti au milieu de son envoi : personne ne lira la réponse.
        catch (IOException e) when (e is not Microsoft.AspNetCore.Http.BadHttpRequestException) { return (null, true); }
        return (content.ToArray(), false);
    }

    /// <summary>« Basic », ou « Bearer nom:motdepasse » pour un outil qui ne sait écrire qu'un jeton.</summary>
    internal static (string Name, byte[] Password)? Credentials(string? header)
    {
        if (header is not { Length: > 0 and <= 2000 } || header.Split(' ', 2, StringSplitOptions.TrimEntries) is not [var kind, { Length: > 0 } value]) return null;
        if (kind.Equals("Basic", StringComparison.OrdinalIgnoreCase))
        {
            try { value = Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
            catch (FormatException) { return null; }
        }
        else if (!kind.Equals("Bearer", StringComparison.OrdinalIgnoreCase)) return null;
        return value.IndexOf(':') is var cut and > 0 and <= MaxText && cut < value.Length - 1 ? (value[..cut], Encoding.UTF8.GetBytes(value[(cut + 1)..])) : null;
    }

    /// <summary>La dernière adresse est celle qu'écrit nginx ; les précédentes, l'appelant a pu les inventer.</summary>
    private static string From(HttpContext http) =>
        ((string?)http.Request.Headers["X-Forwarded-For"])?.Split(',')[^1].Trim() is { Length: > 0 and <= 64 } given ? given : $"{http.Connection.RemoteIpAddress}";

    private static (int, object) No(int status, string error) => (status, new { error });

    private static (int, object) Wait(HttpContext http, PerMinute limit, string error)
    {
        http.Response.Headers.RetryAfter = $"{(int)Math.Ceiling(limit.UntilNext.TotalSeconds)}";
        return No(StatusCodes.Status429TooManyRequests, error);
    }

    private static string Word(KeptAs kept) => kept switch { KeptAs.Already => "duplicate", KeptAs.Full => "full", _ => "ignored" };

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }
}
