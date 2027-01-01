using Kiwibi.Gateway.Cameras;
using Kiwibi.Gateway.Machines;

namespace Kiwibi.Gateway;

/// <summary>
/// La passerelle : dans la maison, elle relie à Kiwibi des matériels du commerce qui ne parlent pas son langage. Elle se
/// fait passer pour une carte par matériel. Tout part d'ici vers Kiwibi : rien n'est à ouvrir sur la box.
/// </summary>
internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.Configure<GatewaySettings>(builder.Configuration.GetSection("Kiwibi"));
        builder.Services.AddHostedService<CameraService>();
        builder.Services.AddHostedService<MachineService>();
        await builder.Build().RunAsync();
    }
}
