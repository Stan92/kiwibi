using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Kiwibi.Application.Infrastructure.Monitoring;

/// <summary>
/// Les mesures techniques propres à Kiwibi, envoyées à Prometheus. Jamais d'identifiant d'appareil, de compte
/// ni d'utilisateur : ce seraient des données personnelles, et chaque valeur différente coûte de la mémoire.
/// </summary>
public sealed class KiwibiMetrics
{
    public const string MeterName = "Kiwibi";

    private readonly Meter _meter;
    private readonly Counter<long> _received;
    private readonly Counter<long> _telemetry;
    private readonly Counter<long> _ignored;
    private readonly Counter<long> _unreadable;
    private readonly Counter<long> _failed;
    private readonly Counter<long> _commands;
    private readonly Histogram<double> _storage;

    public KiwibiMetrics(IMeterFactory factory)
    {
        _meter = factory.Create(MeterName);
        _received = _meter.CreateCounter<long>("kiwibi.messages.received", description: "Messages des appareils, par sorte");
        _telemetry = _meter.CreateCounter<long>("kiwibi.telemetry", description: "Messages de mesures : rangés, déjà reçus ou refusés");
        _ignored = _meter.CreateCounter<long>("kiwibi.values.ignored", description: "Valeurs écartées : impossibles d'après le catalogue");
        _unreadable = _meter.CreateCounter<long>("kiwibi.messages.unreadable", description: "Messages écartés : pas chiffrés avec la clé de l'appareil");
        _failed = _meter.CreateCounter<long>("kiwibi.messages.failed", description: "Messages impossibles à ranger, donc perdus");
        _commands = _meter.CreateCounter<long>("kiwibi.commands.finished", description: "Ordres terminés, par type et par résultat");
        _storage = _meter.CreateHistogram("kiwibi.storage.duration", "s", "Durée de rangement d'un lot, nouveaux essais compris",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [.005, .01, .025, .05, .1, .25, .5, 1, 2.5, 5, 10, 30] });
    }

    public void Received(string kind) => _received.Add(1, new KeyValuePair<string, object?>("kind", kind));

    /// <param name="result">stored, duplicate ou rejected.</param>
    public void Telemetry(string result, int count)
    {
        if (count > 0) _telemetry.Add(count, new KeyValuePair<string, object?>("result", result));
    }

    public void ValueIgnored() => _ignored.Add(1);

    public void MessageUnreadable() => _unreadable.Add(1);

    public void MessageFailed() => _failed.Add(1);

    /// <param name="result">done, failed ou expired.</param>
    public void CommandFinished(string type, string result) => _commands.Add(1, new("type", type), new("result", result));

    public void BatchStored(long startedAt) => _storage.Record(Stopwatch.GetElapsedTime(startedAt).TotalSeconds);

    public void WatchMessaging(Func<bool> connected, Func<int> waiting)
    {
        _meter.CreateObservableGauge("kiwibi.mqtt.connected", () => connected() ? 1 : 0, description: "1 si Kiwibi est relié à Mosquitto");
        _meter.CreateObservableGauge("kiwibi.queue.length", waiting, description: "Messages reçus qui attendent d'être rangés");
    }

    public void WatchDevices(Func<IEnumerable<Measurement<int>>> count) =>
        _meter.CreateObservableGauge("kiwibi.devices", count, description: "Appareils en ligne, hors ligne ou jamais vus");
}
