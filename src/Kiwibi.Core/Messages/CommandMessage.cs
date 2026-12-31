namespace Kiwibi.Core.Messages;

/// <summary>Un ordre, tel qu'il est envoyé à l'appareil.</summary>
public sealed record CommandMessage(string Type, DateTimeOffset ExpiresAt, IReadOnlyDictionary<string, string> Data);
