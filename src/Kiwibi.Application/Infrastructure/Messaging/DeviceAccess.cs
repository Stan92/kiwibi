using Kiwibi.Core;
using System.Text.Json.Nodes;
using Kiwibi.Core.Messages;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>
/// Les accès des appareils à Mosquitto, par son module dynamic-security : un mot de passe par appareil, et
/// un rôle qui le limite à ses propres adresses.
/// </summary>
public sealed class DeviceAccess(MqttConnection mqtt, MqttSettings settings, Topics topics) : IDeviceAccess
{
    public async Task GrantAsync(string deviceId, string key, CancellationToken stop)
    {
        Check(await mqtt.ControlAsync(
        [
            DeviceRole("createRole", deviceId),
            new()
            {
                ["command"] = "createClient", ["username"] = deviceId, ["clientid"] = deviceId, ["password"] = DeviceKey.Password(key),
                ["roles"] = new JsonArray(new JsonObject { ["rolename"] = RoleOf(deviceId) }),
            },
        ], stop));
    }

    /// <summary>Ses droits sont réécrits aussi : un appareil ancien obtient ainsi ceux ajoutés depuis.</summary>
    public async Task ReplaceKeyAsync(string deviceId, string key, CancellationToken stop) =>
        Check(await mqtt.ControlAsync(
        [
            new() { ["command"] = "setClientPassword", ["username"] = deviceId, ["password"] = DeviceKey.Password(key) },
            DeviceRole("modifyRole", deviceId),
        ], stop));

    public async Task RefreshAsync(string deviceId, CancellationToken stop) =>
        Check(await mqtt.ControlAsync([DeviceRole("modifyRole", deviceId)], stop));

    public async Task SetEnabledAsync(string deviceId, bool enabled, CancellationToken stop) =>
        Check(await mqtt.ControlAsync(
            [new() { ["command"] = enabled ? "enableClient" : "disableClient", ["username"] = deviceId }], stop));

    private JsonObject DeviceRole(string command, string deviceId) => Role(RoleOf(deviceId),
        topics.DevicePublications(deviceId).Select(t => ("publishClientSend", t))
            .Concat(topics.DeviceSubscriptions(deviceId).Select(t => ("subscribeLiteral", t))), command);

    public async Task RevokeAsync(string deviceId, CancellationToken stop)
    {
        await mqtt.ControlAsync(
        [
            new() { ["command"] = "deleteClient", ["username"] = deviceId },
            new() { ["command"] = "deleteRole", ["rolename"] = RoleOf(deviceId) },
        ], stop);
        await mqtt.ClearRetainedAsync(topics.Status(deviceId), stop);
        await mqtt.ClearRetainedAsync(topics.Contract(deviceId), stop);
    }

    public static JsonObject Role(string name, IEnumerable<(string Right, string Topic)> rights, string command = "createRole") => new()
    {
        ["command"] = command,
        ["rolename"] = name,
        ["acls"] = new JsonArray([.. rights.Select(r => new JsonObject
        {
            ["acltype"] = r.Right, ["topic"] = r.Topic, ["allow"] = true,
        })]),
    };

    private string RoleOf(string deviceId) => $"device-{settings.Root}-{deviceId}";

    private static void Check(string[] errors)
    {
        if (errors.Length > 0) throw new InvalidOperationException($"Mosquitto a refusé : {string.Join(", ", errors)}");
    }
}
