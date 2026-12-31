using System.Text.Json.Nodes;
using Kiwibi.Application.Sandbox;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Messages;

namespace Kiwibi.Application.Infrastructure.Messaging;

/// <summary>
/// Le compte Mosquitto du bac à sable : il lit, sans rien écrire, les adresses des « Ma carte » des espaces ouverts,
/// pour en montrer le journal au visiteur. Un droit ajouté à chaque espace, retiré à son effacement. Mosquitto coupe
/// ce compte quand ses droits changent : le bac à sable se reconnecte et se réabonne.
/// </summary>
public sealed class SandboxWatcher(MqttConnection mqtt, MqttSettings mqttSettings, SandboxSettings settings, Topics topics)
{
    private string Name => DemoCards.WatcherName(mqttSettings.Root);

    public async Task WatchAsync(string deviceId, CancellationToken stop)
    {
        // Le rôle et le compte existent déjà après le premier espace : Mosquitto répond par une erreur, sans effet.
        await mqtt.ControlAsync([DeviceAccess.Role(Name, [])], stop);
        var password = DemoCards.WatcherPassword(settings.Secret);
        var created = await mqtt.ControlAsync([new()
        {
            ["command"] = "createClient", ["username"] = Name, ["password"] = password,
            ["roles"] = new JsonArray(new JsonObject { ["rolename"] = Name }),
        }], stop);
        // Déjà là : son mot de passe suit le secret, qui a pu changer.
        if (created.Length > 0) await mqtt.ControlAsync([new() { ["command"] = "setClientPassword", ["username"] = Name, ["password"] = password }], stop);
        await mqtt.ControlAsync([Acl("addRoleACL", deviceId)], stop);
    }

    public Task ForgetAsync(string deviceId, CancellationToken stop) => mqtt.ControlAsync([Acl("removeRoleACL", deviceId)], stop);

    private JsonObject Acl(string command, string deviceId) => command == "addRoleACL"
        ? new() { ["command"] = command, ["rolename"] = Name, ["acltype"] = "subscribePattern", ["topic"] = topics.All(deviceId), ["allow"] = true }
        : new() { ["command"] = command, ["rolename"] = Name, ["acltype"] = "subscribePattern", ["topic"] = topics.All(deviceId) };
}
