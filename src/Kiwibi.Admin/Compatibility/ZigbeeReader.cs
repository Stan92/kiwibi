using System.Text;
using System.Text.Json;
using Jint;
using Jint.Native;
using Kiwibi.Core.Compatibility;

namespace Kiwibi.Admin.Compatibility;

/// <summary>
/// Lit la bibliothèque d'appareils de Zigbee2MQTT, écrite en JavaScript, sans Node : Jint l'exécute, sans lui donner ni
/// disque, ni réseau, ni accès à .NET. Lancé dans un programme à part (« lire-zigbee »), qui rend en s'arrêtant les
/// quelque 630 Mo qu'il lui faut quelques secondes.
/// </summary>
public sealed class ZigbeeReader
{
    public const string Command = "lire-zigbee";
    public const string Library = "zigbee-herdsman-converters";

    /// <summary>Ce dont elle a vraiment besoin. Tout le reste (port série, disque, réseau) devient un objet qui ne fait rien.</summary>
    public static readonly string[] Needed =
        [Library, "zigbee-herdsman", "semver", "fast-deep-equal", "iconv-lite", "safer-buffer", "slip", "debounce", "ms"];

    /// <summary>Le peu de Node qu'elle attend en se chargeant.</summary>
    private const string Surroundings = """
        globalThis.global = globalThis;
        globalThis.process = { env: {}, platform: 'none', version: 'v24.0.0', versions: { node: '24.0.0' }, nextTick() {}, cwd: () => '/', on() {}, argv: [], hrtime: { bigint: () => 0n } };
        globalThis.setTimeout = globalThis.setInterval = globalThis.setImmediate = () => ({ unref() {}, ref() {} });
        globalThis.clearTimeout = globalThis.clearInterval = () => {};
        globalThis.console = { log() {}, warn() {}, error() {}, debug() {}, info() {} };
        globalThis.Buffer = class Buffer extends Uint8Array {
          static from(x, e) {
            if (typeof x === 'string') {
              const a = [];
              if (e === 'hex') for (let i = 0; i + 1 < x.length; i += 2) a.push(parseInt(x.substr(i, 2), 16));
              else for (const c of unescape(encodeURIComponent(x))) a.push(c.charCodeAt(0));
              x = a;
            }
            const b = new Buffer(x.length);
            for (let i = 0; i < x.length; i++) b[i] = x[i];
            return b;
          }
          static alloc(n, f) { const b = new Buffer(n); if (typeof f === 'number') b.fill(f); return b; }
          static allocUnsafe(n) { return new Buffer(n); }
          static isBuffer(x) { return x instanceof Buffer; }
          static concat(l) { return Buffer.from(l.flatMap((b) => [...b])); }
          static byteLength(s) { return Buffer.from(s).length; }
        };
        globalThis.nothing = () => {
          const f = function () {};
          return new Proxy(f, {
            get: (t, k) => k === 'prototype' ? t.prototype : k === Symbol.toPrimitive ? () => '' : k === '__esModule' ? true : k === 'then' ? undefined : (t[k] ??= nothing()),
            apply: () => nothing(), construct: () => ({}),
          });
        };
        globalThis.events = class EventEmitter { on() { return this; } once() { return this; } emit() {} off() { return this; } removeListener() {} removeAllListeners() {} setMaxListeners() {} };
        events.EventEmitter = events; events.default = events;
        globalThis.assertion = Object.assign((v, m) => { if (!v) throw new Error(m ?? 'assert'); }, { ok: (v) => { if (!v) throw new Error('assert'); }, strict() {}, equal() {}, deepStrictEqual() {}, strictEqual() {} });
        assertion.default = assertion; assertion.strict = assertion;
        """;

    /// <summary>Chaque appareil, et ceux vendus sous un autre nom, dans la forme exacte que Zigbee2MQTT envoie à Kiwibi.</summary>
    private const string Describe = """
        (library, definitions, found) => {
          for (const raw of definitions ?? []) {
            try {
              const d = library.prepareDefinition(raw);
              const exposes = typeof d.exposes === 'function' ? d.exposes({ isDummyDevice: true }, {}) : d.exposes;
              const add = (vendor, model, description) => found(JSON.stringify({
                ieee_address: '0x0000000000000001', friendly_name: 'x', supported: true, type: 'EndDevice', definition: { vendor, model, description, exposes },
              }));
              add(d.vendor, d.model, d.description);
              for (const same of d.whiteLabel ?? []) add(same.vendor, same.model ?? d.model, same.description ?? d.description);
            } catch { }
          }
        }
        """;

    private readonly string _modules;
    private readonly Dictionary<string, JsValue> _loaded = [];
    private readonly Engine _engine = new(o =>
    {
        o.LimitRecursion(2000);
        o.TimeoutInterval(TimeSpan.FromMinutes(3));
        o.LimitMemory(3_000_000_000);
    });

    private ZigbeeReader(string modules) => _modules = Path.GetFullPath(modules);

    /// <summary>Lit les modules rangés dans ce dossier, et rend les lignes de la liste.</summary>
    public static string[] Read(string modules) => new ZigbeeReader(modules).Read();

    /// <summary>Le programme à part : lit <paramref name="modules"/>, écrit <paramref name="target"/>.</summary>
    public static int Run(string modules, string target)
    {
        try
        {
            File.WriteAllLines(target, Read(modules), new UTF8Encoding(false));
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"{e.GetType().Name} : {e.Message}");
            return 1;
        }
    }

    private string[] Read()
    {
        _engine.Execute(Surroundings);
        var library = Require(Library, _modules);
        var describe = _engine.Evaluate(Describe);
        List<string> lines = [];
        var found = JsValue.FromObject(_engine, new Action<string>(json => { if (ZigbeeUpdate.Line(json) is { } line) lines.Add(line); }));
        var devices = Path.Combine(_modules, Library, "dist", "devices");
        foreach (var file in Directory.GetFiles(devices, "*.js").Select(Path.GetFileName).Where(f => f != "index.js").Order(StringComparer.Ordinal))
            _engine.Invoke(describe, library, Require("./" + file, devices).AsObject().Get("definitions"), found);
        return ZigbeeUpdate.Sort(lines);
    }

    private JsValue Require(string name, string from)
    {
        switch (name.Replace("node:", ""))
        {
            case "events": return _engine.GetValue("events");
            case "assert": return _engine.GetValue("assertion");
            case "buffer": return _engine.Evaluate("({ Buffer })");
        }
        if (!name.StartsWith('.') && !Needed.Contains(name.Split('/')[0])) return _engine.Evaluate("nothing()");

        var path = Resolve(name, from) ?? throw new FileNotFoundException($"{name} est introuvable");
        if (_loaded.TryGetValue(path, out var known)) return known.AsObject().Get("exports");
        if (path.EndsWith(".json"))
            return (_loaded[path] = _engine.Invoke(_engine.Evaluate("(t) => ({ exports: JSON.parse(t) })"), File.ReadAllText(path))).AsObject().Get("exports");

        // Rangé avant d'être lu : deux modules peuvent s'appeler l'un l'autre.
        var module = _loaded[path] = _engine.Evaluate("({ exports: {} })");
        var folder = Path.GetDirectoryName(path)!;
        var body = _engine.Evaluate($"(function (module, exports, require, __dirname, __filename) {{{File.ReadAllText(path)}\n}})", Path.GetFileName(path));
        _engine.Invoke(body, module, module.AsObject().Get("exports"), new Func<string, JsValue>(n => Require(n, folder)), "/", "/module.js");
        return module.AsObject().Get("exports");
    }

    /// <summary>Jamais hors du dossier des modules.</summary>
    private string? Resolve(string name, string from)
    {
        if (name.StartsWith('.')) return Find(Path.Combine(from, name));
        var folder = Path.Combine(_modules, name);
        if (File.Exists(Path.Combine(folder, "package.json")))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "package.json")));
            return Find(Path.Combine(folder, json.RootElement.TryGetProperty("main", out var main) ? main.GetString()! : "index.js"));
        }
        // « zigbee-herdsman-converters/lib/… » désigne son dossier « dist/lib ».
        var parts = name.Split('/', 2);
        return Find(folder) ?? (parts.Length == 2 ? Find(Path.Combine(_modules, parts[0], "dist", parts[1])) : null);
    }

    private string? Find(string path)
    {
        path = Path.GetFullPath(path);
        return path.StartsWith(_modules + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? new[] { path, path + ".js", path + ".json", Path.Combine(path, "index.js") }.FirstOrDefault(File.Exists) : null;
    }
}
