using System.Globalization;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Sensors;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Sensors;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Machines;

/// <summary>Un boîtier qui sait lire des machines, et ses lignes.</summary>
/// <param name="Writes">Il peut aussi y écrire : réglé sur place, Kiwibi n'y change rien.</param>
public sealed record MachineBoxView(string Id, string Name, Guid PlaceId, bool Online, List<MachineLine> Lines, bool Writes);

/// <summary>Comment joindre une machine, avant de l'ajouter ou ensuite.</summary>
public sealed record MachineWay(string? BoxId, string? Line, int Unit, int Speed, string? Parity, int StopBits)
{
    internal Dictionary<string, string> ToData() => new()
    {
        [MachineTalk.Line] = Line!, [MachineTalk.Unit] = Text(Unit), [MachineTalk.Speed] = Text(Speed), [MachineTalk.Parity] = Parity!, [MachineTalk.StopBits] = Text(StopBits),
    };

    internal static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Les boîtiers des lieux que gère la personne. Null : elle ne gère rien.</summary>
public sealed record ListMachineBoxes;

public sealed class ListMachineBoxesHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListMachineBoxes, List<MachineBoxView>?>
{
    public async Task<List<MachineBoxView>?> HandleAsync(ListMachineBoxes query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || current.Kind == AccountKind.Sandbox) return null;
        var boxes = await db.Devices.AsNoTracking().Where(d => d.Capabilities.Contains(MachineTalk.Read))
            .OrderByDescending(d => d.Online).ThenBy(d => d.Name).Select(d => new { d.Id, d.Name, d.PlaceId, d.Online, d.State }).ToListAsync(stop);
        return [.. boxes.Select(b => new MachineBoxView(b.Id, b.Name, b.PlaceId, b.Online, MachineTalk.ReadLines(b.State.GetValueOrDefault(MachineTalk.Lines)), MachineBoxes.Writes(b.State)))];
    }
}

/// <summary>Retrouve un boîtier que gère la personne, et lui parle.</summary>
public sealed class MachineBoxes(KiwibiDbContext db, MachineQuestions questions)
{
    internal static readonly Error Quiet = new(ErrorKind.Conflict, T("Le boîtier n'a pas répondu. Réessayez dans un instant."));

    internal static bool Writes(IReadOnlyDictionary<string, string> state) => state.GetValueOrDefault(MachineTalk.Writes) == "on";

    /// <summary>Combien de mesures ce boîtier garde par machine pendant une coupure.</summary>
    internal static int Keeps(IReadOnlyDictionary<string, string> state) =>
        int.TryParse(state.GetValueOrDefault(MachineTalk.Kept), NumberStyles.None, CultureInfo.InvariantCulture, out var kept) && kept is > 0 and <= 1_000_000 ? kept : MachineTalk.OldKept;

    /// <summary>Un boîtier en ligne, et cette ligne parmi les siennes.</summary>
    public async Task<Result<Device>> FindAsync(string? id, string? line, CancellationToken stop)
    {
        if (await db.Devices.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id && d.Capabilities.Contains(MachineTalk.Read), stop) is not { } box)
            return Error.Invalid(T("Choisissez un boîtier."));
        if (!box.Online) return new Error(ErrorKind.Conflict, T($"« {box.Name} » est hors ligne : vérifiez qu'il est allumé et relié à Internet."));
        return MachineTalk.ReadLines(box.State.GetValueOrDefault(MachineTalk.Lines)).Any(l => l.Id == line) ? box
            : Error.Invalid(T("Choisissez où la machine est branchée."));
    }

    /// <summary>Interroge la machine que l'on est en train de décrire.</summary>
    public async Task<Result<Reply>> AskAsync(MachineWay way, string type, Action<Dictionary<string, string>> complete, TimeSpan patience, CancellationToken stop)
    {
        if (MachineSheet.CheckReach(way.Unit, way.Speed, way.Parity, way.StopBits) is { } wrong) return Error.Invalid(wrong);
        var found = await FindAsync(way.BoxId, way.Line, stop);
        if (found.Value is not { } box) return found.Error!;
        var data = way.ToData();
        complete(data);
        return await questions.AskAsync(box, type, data, patience, stop) is { } reply ? reply : Quiet;
    }

    /// <summary>Les réponses dans l'ordre des questions ; <c>null</c> : la machine se tait.</summary>
    public async Task<Result<MachineAnswers>> ReadAsync(MachineWay way, IReadOnlyCollection<RegisterBlock> blocks, CancellationToken stop)
    {
        var asked = await AskAsync(way, MachineTalk.Read, data => data[MachineTalk.Blocks] = MachineTalk.Write(blocks), TimeSpan.FromSeconds(15), stop);
        if (asked.Value is not { } reply) return asked.Error!;
        if (reply is { Ok: false, Error: MachineTalk.Silent }) return new MachineAnswers(null);
        return reply.Ok && MachineTalk.ReadAnswers(reply.Data) is var answers && answers.Count == blocks.Count ? new MachineAnswers(answers) : Quiet;
    }
}

/// <param name="Words">Une réponse par question, null pour celle qu'elle refuse. Null : la machine se tait.</param>
public sealed record MachineAnswers(List<ushort[]?>? Words);

/// <summary>Une case qui répond.</summary>
/// <param name="Measure">Ce que ce pourrait être, d'après sa valeur seule.</param>
public sealed record MachineCellView(RegisterArea Area, int Address, int Word, string? Measure);

/// <param name="Silent">La machine n'a pas répondu du tout.</param>
public sealed record MachineCellsView(bool Silent, List<MachineCellView> Cells);

/// <summary>Lit des cases une par une : bien des machines refusent toute la question pour une seule qui manque.</summary>
/// <param name="Cells">« input:1 », « holding:257 ».</param>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record ReadMachineCells(MachineWay Way, string[]? Cells);

public sealed class ReadMachineCellsHandler(MachineBoxes boxes) : ICommandHandler<ReadMachineCells, MachineCellsView>
{
    public async Task<Result<MachineCellsView>> HandleAsync(ReadMachineCells command, CancellationToken stop)
    {
        if (MachineTalk.ReadBlocks(string.Join(' ', (command.Cells ?? []).Select(c => $"{c}:1"))) is not { } blocks) return Error.Invalid(T("Ces cases n'existent pas."));
        var read = await boxes.ReadAsync(command.Way, blocks, stop);
        if (read.Value is not { } answers) return read.Error!;
        return new MachineCellsView(answers.Words is null, [.. blocks.Zip(answers.Words ?? []).Where(a => a.Second is [_])
            .Select(a => new MachineCellView(a.First.Area, a.First.Start, a.Second![0],
                a.First.Area is RegisterArea.Input or RegisterArea.Holding ? RegisterGuesses.MeasureOf(a.Second[0]) : null))]);
    }
}

/// <param name="Spot">Où et comment lire : à garder tel quel dans la description.</param>
public sealed record MachineGuessView(string Spot, RegisterArea Area, int Address, double Factor, double Value, bool Likely);

/// <param name="Silent">La machine n'a pas répondu du tout. Sinon, sans lecture possible, elle refuse ce numéro.</param>
/// <param name="Unread">Pour un bouton : les cases qu'elle ne montre pas, et qui s'écrivent peut-être quand même.</param>
public sealed record MachineGuessesView(bool Silent, List<MachineGuessView> Guesses, List<string> Unread);

/// <summary>Lit une valeur d'après son numéro dans la notice, et propose les façons de la comprendre.</summary>
/// <param name="Measure">Ce que la personne cherche. Null : une mesure à elle.</param>
/// <param name="State">Elle cherche un état : marche, ouverture, alerte.</param>
/// <param name="Area">Une case trouvée en explorant : sa table est déjà connue, et son numéro est le vrai. Null : toutes.</param>
/// <param name="Writable">Elle cherche ce qu'elle pourra régler : seulement les deux tables qui s'écrivent.</param>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record GuessMachineValue(MachineWay Way, string? Number, string? Measure, string? Unit, bool State, RegisterArea? Area = null, bool Writable = false);

public sealed class GuessMachineValueHandler(MachineBoxes boxes) : ICommandHandler<GuessMachineValue, MachineGuessesView>
{
    /// <summary>Un grand nombre prend quatre cases ; près de la fin d'une table, il y en a moins.</summary>
    private static readonly int[] Sizes = [4, 2, 1];

    public async Task<Result<MachineGuessesView>> HandleAsync(GuessMachineValue command, CancellationToken stop)
    {
        var places = NoticeNumber.Places(command.Number);
        if (places.Count == 0) return Error.Invalid(T("Tapez le numéro écrit dans la notice : 1, 30001 ou 0x0001."));
        if (command.Area is { } area) places = [(area, places[^1].Address)];
        else if (command.State)
            places = [.. places, .. places.Select(p => p.Address).Distinct().SelectMany(a => new[] { (RegisterArea.Coil, a), (RegisterArea.Discrete, a) })];
        if (command.Writable) places = [.. places.Where(p => p.Area is RegisterArea.Holding or RegisterArea.Coil)];
        if (places.Count == 0) return Error.Invalid(T("Ce numéro est celui d'une mesure : elle se lit, et ne se règle pas."));
        List<RegisterBlock> blocks = [.. places.SelectMany(p => (command.State ? [1] : Sizes).Where(s => p.Address + s - 1 <= RegisterSpot.MaxAddress)
            .Select(s => new RegisterBlock(p.Area, p.Address, s))).Take(MachineTalk.MaxBlocks)];
        var read = await boxes.ReadAsync(command.Way, blocks, stop);
        if (read.Value is not { } answers) return read.Error!;
        if (answers.Words is not { } words) return new MachineGuessesView(true, [], []);

        var guesses = blocks.Zip(words).Where(a => a.Second is not null).DistinctBy(a => (a.First.Area, a.First.Start)).SelectMany(a => command.State
            ? [Raw(a.First, a.Second![0])]
            : RegisterGuesses.Of(a.First.Area, a.First.Start, a.Second, command.Measure, command.Unit)
                .Select(g => new MachineGuessView(g.Spot.ToString(), g.Spot.Area, g.Spot.Address, g.Factor, g.Value, g.Likely)));
        List<string> unread = command is { Writable: true, State: true }
            ? [.. blocks.Zip(words).Where(a => a.Second is null).Select(a => StateSpot(a.First).ToString()).Distinct()] : [];
        return new MachineGuessesView(false, [.. guesses.OrderByDescending(g => g.Likely).Take(RegisterGuesses.Most)], unread);
    }

    private static MachineGuessView Raw(RegisterBlock block, ushort word) => new(StateSpot(block).ToString(), block.Area, block.Start, 1, word, word <= 1);

    private static RegisterSpot StateSpot(RegisterBlock block) =>
        new(block.Area, block.Start, block.Area is RegisterArea.Coil or RegisterArea.Discrete ? RegisterShape.Bit : RegisterShape.UInt16);
}

/// <summary>Les adresses qui répondent, et la suite à essayer.</summary>
/// <param name="Next">Null : toutes ont été essayées.</param>
public sealed record FoundMachinesView(ushort[] Units, int? Next);

/// <summary>Cherche quelles machines répondent, quelques adresses à la fois à partir de <see cref="MachineWay.Unit"/>.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record FindMachines(MachineWay Way);

public sealed class FindMachinesHandler(MachineBoxes boxes) : ICommandHandler<FindMachines, FoundMachinesView>
{
    public async Task<Result<FoundMachinesView>> HandleAsync(FindMachines command, CancellationToken stop)
    {
        var until = Math.Min(command.Way.Unit + MachineTalk.MaxFind - 1, MachineSheet.MaxUnit);
        var asked = await boxes.AskAsync(command.Way, MachineTalk.Find, data => data[MachineTalk.Until] = MachineWay.Text(until), TimeSpan.FromSeconds(15), stop);
        if (asked.Value is not { } reply) return asked.Error!;
        return reply.Ok && MachineTalk.ReadWords(reply.Data) is { } units ? new FoundMachinesView(units, until < MachineSheet.MaxUnit ? until + 1 : null) : MachineBoxes.Quiet;
    }
}

/// <param name="Item">Null : la machine n'a rien répondu de bon pour cette valeur.</param>
public sealed record MachineTrialView(string Path, PreviewItemView? Item);

/// <param name="Problem">Pourquoi ces valeurs ne peuvent pas être enregistrées telles quelles.</param>
/// <param name="Silent">La machine n'a pas répondu du tout.</param>
public sealed record MachineTrialsView(Text? Problem, bool Silent, List<MachineTrialView> Values);

/// <summary>Lit maintenant les valeurs choisies, comme le boîtier le fera ensuite. N'enregistre rien.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record TryMachineValues(MachineWay Way, ValueRule[]? Values);

public sealed class TryMachineValuesHandler(MachineBoxes boxes, CatalogCache catalogs) : ICommandHandler<TryMachineValues, MachineTrialsView>
{
    public async Task<Result<MachineTrialsView>> HandleAsync(TryMachineValues command, CancellationToken stop)
    {
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var common = PreviewSensorRuleHandler.Common(catalog);
        var way = command.Way;
        var given = new MachineSheet(way.Line!, way.Unit, way.Speed, way.Parity!, way.StopBits, MachineSheet.MinEvery, new SensorRule(null, command.Values ?? []));
        var (sheet, error) = MachineSheet.Check(given, null, common);
        if (sheet is null) return new MachineTrialsView(error, false, []);

        var answers = new Dictionary<RegisterBlock, ushort[]>();
        // Une case refusée fait refuser toutes celles lues avec elle : elles sont alors reprises une par une.
        List<RegisterBlock> grouped = sheet.Blocks(), refused = [];
        foreach (var part in grouped.Chunk(MachineTalk.MaxBlocks))
            if (await ReadAsync(way, part, answers, refused, stop) is { } problem) return problem;
        foreach (var part in sheet.Spots().Where(one => refused.Any(r => r.Holds(one) && r != one)).Chunk(MachineTalk.MaxBlocks))
            if (await ReadAsync(way, part, answers, null, stop) is { } problem) return problem;

        var items = PreviewSensorRuleHandler.Items(catalog.For(sheet.ToContract()), sheet.Rule, sheet.Read(answers)).ToList();
        return new MachineTrialsView(null, false,
            [.. sheet.Rule.Values.Where(v => v.Use != ValueUse.Ignore).Select(v => new MachineTrialView(v.Path, items.FirstOrDefault(i => i.Rule.Path == v.Path).Item))]);
    }

    /// <summary>Ce qui empêche de continuer ; null, tout va bien.</summary>
    private async Task<Result<MachineTrialsView>?> ReadAsync(
        MachineWay way, RegisterBlock[] blocks, Dictionary<RegisterBlock, ushort[]> answers, List<RegisterBlock>? refused, CancellationToken stop)
    {
        var read = await boxes.ReadAsync(way, blocks, stop);
        if (read.Value is not { } found) return read.Error!;
        if (found.Words is not { } words) return new MachineTrialsView(null, true, []);
        foreach (var (block, answer) in blocks.Zip(words))
            if (answer is not null) answers[block] = answer;
            else refused?.Add(block);
        return null;
    }
}
