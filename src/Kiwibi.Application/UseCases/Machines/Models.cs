using Kiwibi.Application.Domain;
using Kiwibi.Application.Sensors;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Search;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Application.Machines;

/// <param name="About">Une phrase, presque toujours en anglais.</param>
public sealed record ModelFound(string Id, string Vendor, string Model, string About);

/// <summary>Des modèles de machines déjà décrits par d'autres.</summary>
public interface IModelLibrary
{
    int Count { get; }
    List<ModelFound> Search(string text, int most);
    /// <summary>Null : aucun modèle ne porte cet identifiant.</summary>
    /// <exception cref="ServiceUnavailableException">La fiche n'a pas pu être lue.</exception>
    Task<MachineModel?> OpenAsync(string id, CancellationToken stop);
}

/// <param name="Count">Tous les modèles connus. Zéro : ce serveur n'a pas de liste.</param>
public sealed record ModelsView(int Count, List<ModelFound> Found);

/// <summary>Cherche un modèle par sa marque ou son nom. Null : la personne ne gère rien.</summary>
public sealed record SearchMachineModels(string? Text);

public sealed class SearchMachineModelsHandler(CurrentAccount current, IModelLibrary? library = null) : IQueryHandler<SearchMachineModels, ModelsView?>
{
    private const int Most = 20;

    public Task<ModelsView?> HandleAsync(SearchMachineModels query, CancellationToken stop) => Task.FromResult(
        current.Role > MemberRole.Administrator ? null : library is null ? new ModelsView(0, [])
        : new ModelsView(library.Count, SearchText.Clean(query.Text) is { } text ? library.Search(text, Most) : []));
}

/// <param name="Values">De quoi choisir ; les sortes de mesures et d'états sont celles des capteurs du commerce.</param>
public sealed record MachineModelView(string Name, int Unit, int Speed, string Parity, int StopBits, List<ModelValue> Values, List<MachineControl> Controls);

[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record OpenMachineModel(string Id);

public sealed class OpenMachineModelHandler(IModelLibrary? library = null) : ICommandHandler<OpenMachineModel, MachineModelView>
{
    /// <summary>Quelques automates en décrivent des milliers : personne ne les parcourrait dans une page.</summary>
    private const int MaxValues = 1000;

    public async Task<Result<MachineModelView>> HandleAsync(OpenMachineModel command, CancellationToken stop)
    {
        if (library is null || await library.OpenAsync(command.Id, stop) is not { } model) return Error.NotFound;
        return new MachineModelView(model.Name, model.Unit, model.Speed, model.Parity, model.StopBits, [.. model.Values.Take(MaxValues)], [.. model.Controls.Take(MaxValues)]);
    }
}

/// <summary>Les sortes de mesures et d'états qu'une valeur peut prendre.</summary>
public sealed record MachineWordsView(List<MeasureChoiceView> Measures, List<StateChoiceView> States)
{
    /// <summary>Sans les mots montrés tels quels : une machine ne répond que des nombres.</summary>
    public static MachineWordsView Now => new(MeasureChoiceView.All, [.. StateChoiceView.All.Where(s => s.Use != ValueUse.Text)]);
}
