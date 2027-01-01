using Kiwibi.Core.Modbus;

namespace Kiwibi.Application.Domain;

/// <summary>Ce qu'une machine Modbus a de plus qu'un appareil : sa description, et le boîtier qui la lit.</summary>
public sealed class Machine : IAccountOwned
{
    /// <summary>L'appareil qu'elle est devenue.</summary>
    public required string DeviceId { get; set; }
    public Guid AccountId { get; set; }
    /// <summary>Null : son boîtier a été effacé, plus rien ne la lit.</summary>
    public string? BoxId { get; set; }
    public required MachineSheet Sheet { get; set; }
}
