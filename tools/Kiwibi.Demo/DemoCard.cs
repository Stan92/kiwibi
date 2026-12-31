using System.Text;
using System.Text.Json;
using Kiwibi.Core.Catalog;
using Kiwibi.Simulator;

namespace Kiwibi.Demo;

/// <summary>Où se trouve le Mosquitto de Kiwibi.</summary>
public sealed record Broker(string Host, int Port, bool Tls, string Root);

/// <summary>Un ordre reçu par une carte : quand, lequel, avec quelles données, et s'il a réussi.</summary>
public sealed record ReceivedOrder(DateTimeOffset At, string Type, IReadOnlyDictionary<string, string> Data, bool Ok);

/// <summary>
/// Une carte de démonstration : reliée par un vrai code, elle parle comme la vraie carte qu'elle imite. Dans le bac à
/// sable, on peut aussi « la toucher » : faire arriver un événement, changer une mesure, la débrancher, la redémarrer.
/// </summary>
public sealed class DemoCard : IAsyncDisposable
{
    /// <summary>Les derniers ordres gardés pour la fiche de la carte.</summary>
    public const int KeptOrders = 12;

    private readonly DemoProfile _profile;
    private readonly SimulatedDevice _device;
    private readonly Dictionary<string, double> _values;
    private readonly LinkedList<ReceivedOrder> _orders = new();
    /// <summary>Faux pendant un débranchement ou un redémarrage : la carte ne se relie pas d'elle-même.</summary>
    private volatile bool _plugged = true;

    public DemoCard(string name, DemoProfile profile, string device, string key, Broker broker, Action<string> log)
    {
        Name = name;
        _profile = profile;
        var wire = Wire(profile.Contract);
        Contract = DeviceContract.Read(Encoding.UTF8.GetBytes(wire)).Value
            ?? throw new InvalidDataException($"{name} : contrat illisible");
        _values = profile.Measures.ToDictionary(m => m.Code, m => m.Start);
        _device = new(device, key, broker.Host, broker.Port, broker.Root)
        {
            Contract = wire,
            OnlyDescribed = true,
            Common = profile.Common ?? [],
            Version = profile.Version,
            Starting = profile.Settings ?? new Dictionary<string, string>(),
            Tls = broker.Tls,
            Pictures = DemoPhotos.For,
            Log = text => log($"{name} : {text}"),
        };
        _device.Obeyed += Remember;
    }

    public string Name { get; }
    /// <summary>Un ordre vient d'être traité : ce qu'elle montre a pu changer.</summary>
    public event Action? Changed;
    public DemoProfile Profile => _profile;
    /// <summary>Son contrat, tel que Kiwibi le lit.</summary>
    public DeviceContract Contract { get; }
    public bool IsConnected => _device.IsConnected;
    public bool Plugged => _plugged;
    /// <summary>Vrai pendant un redémarrage : éteinte, elle revient d'elle-même.</summary>
    public bool Restarting { get; private set; }
    public string Version => _profile.Version;
    /// <summary>Ses photos accompagnent ses événements, comme la caméra : elle sait en prendre une sur ordre.</summary>
    public bool TakesPhotos => Contract.Orders.Any(o => o.Code == "take_photo");

    /// <summary>Ses dernières mesures.</summary>
    public IReadOnlyDictionary<string, double> Values
    {
        get { lock (_values) return new Dictionary<string, double>(_values); }
    }

    public IReadOnlyDictionary<string, string> Settings => _device.Settings;
    public Element[] Elements => _device.CurrentElements;

    /// <summary>Les derniers ordres reçus, du plus récent au plus ancien.</summary>
    public IReadOnlyList<ReceivedOrder> Orders
    {
        get { lock (_orders) return [.. _orders]; }
    }

    /// <summary>Le contrat tel qu'une carte l'envoie ; celui recopié de la base de Kiwibi (sans « contract ») y est remis.</summary>
    public static string Wire(JsonElement contract) => contract.TryGetProperty("contract", out _)
        ? contract.GetRawText() : DeviceContract.FromJson(contract.GetRawText()).ToWire();

    /// <summary>Un tour de vie : se relier si besoin, envoyer ses mesures, peut-être un événement.</summary>
    public async Task TickAsync(TimeSpan elapsed, Random random, CancellationToken stop)
    {
        if (!_plugged) return;
        if (!_device.IsConnected)
        {
            try { await _device.ConnectAsync(stop); _device.Log("en ligne"); }
            catch (Exception e) when (!stop.IsCancellationRequested) { _device.Log($"connexion impossible : {e.Message}"); return; }
        }
        Dictionary<string, double> values;
        lock (_values)
        {
            foreach (var spec in _profile.Measures) _values[spec.Code] = Wander.Next(_values[spec.Code], spec, elapsed, random);
            values = new(_values);
        }
        try
        {
            await _device.ResendAsync(TimeSpan.FromSeconds(10), stop);
            if (values.Count > 0) await _device.MeasureAsync(values, stop);
            foreach (var spec in _profile.Events.Where(e => Wander.Happens(e, elapsed, random))) await HappenAsync(spec.Type);
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { _device.Log($"envoi remis à plus tard : {e.Message}"); }
    }

    /// <summary>Fait arriver un de ses événements, avec sa photo si elle en prend.</summary>
    public async Task HappenAsync(string type)
    {
        var data = new Dictionary<string, string>(_profile.Events.FirstOrDefault(e => e.Type == type)?.Values ?? []);
        if (TakesPhotos)
        {
            if (type == "person") data.TryAdd("score", "80");
            await _device.SnapshotAsync(type, data);
        }
        else await _device.ReportAsync(type, data);
        _device.Log($"événement « {type} »");
    }

    /// <summary>Change une mesure à la main, dans ses bornes, et l'envoie tout de suite.</summary>
    public async Task SetAsync(string code, double value, CancellationToken stop)
    {
        if (_profile.Measures.FirstOrDefault(m => m.Code == code) is not { } spec) return;
        Dictionary<string, double> values;
        lock (_values)
        {
            _values[code] = Math.Round(Math.Clamp(value, spec.Min, spec.Max), spec.Decimals);
            values = new(_values);
        }
        await _device.MeasureAsync(values, stop);
    }

    /// <summary>Débranchée : elle disparaît sans prévenir, et ne revient qu'une fois rebranchée.</summary>
    public async Task UnplugAsync()
    {
        _plugged = false;
        await _device.DropAsync();
    }

    public async Task PlugAsync(CancellationToken stop)
    {
        _plugged = true;
        if (!_device.IsConnected) await _device.ConnectAsync(stop);
    }

    /// <summary>Redémarre (« software ») ou plante (« crash ») puis revient, en annonçant pourquoi.</summary>
    public async Task RestartAsync(string reason, CancellationToken stop)
    {
        _plugged = false;
        Restarting = true;
        try { await _device.RestartAsync(reason, stop); }
        finally
        {
            Restarting = false;
            _plugged = true;
        }
    }

    private void Remember(string type, IReadOnlyDictionary<string, string> data, bool ok)
    {
        lock (_orders)
        {
            _orders.AddFirst(new ReceivedOrder(DateTimeOffset.UtcNow, type, data, ok));
            while (_orders.Count > KeptOrders) _orders.RemoveLast();
        }
        Changed?.Invoke();
    }

    public ValueTask DisposeAsync() => _device.DisposeAsync();
}
