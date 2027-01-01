using System.Collections.Concurrent;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Modbus;

namespace Kiwibi.Application.Machines;

/// <summary>Les questions posées à des boîtiers, et pas encore répondues. En mémoire : sans personne pour attendre, la réponse ne sert à rien.</summary>
public sealed class OpenQuestions
{
    private readonly ConcurrentDictionary<(string Device, Guid Id), TaskCompletionSource<Reply>> _asked = new();

    public Task<Reply> Expect(string device, Guid id) =>
        _asked.GetOrAdd((device, id), _ => new TaskCompletionSource<Reply>(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    public void Forget(string device, Guid id) => _asked.TryRemove((device, id), out _);

    /// <summary>Faux : ce n'est pas la réponse à une question.</summary>
    public bool Answered(string device, Guid id, Reply reply) => _asked.TryGetValue((device, id), out var waiting) && waiting.TrySetResult(reply);
}

/// <summary>
/// Pose une question à un boîtier et attend sa réponse. Rien n'en est rangé parmi les commandes : ce n'en est pas une, et
/// celle qui confie une machine au boîtier porte une clé.
/// </summary>
public sealed class MachineQuestions(OpenQuestions open, IDeviceCommandSender sender, TimeProvider clock)
{
    /// <summary>Null : le boîtier n'a pas répondu à temps.</summary>
    public async Task<Reply?> AskAsync(Device box, string type, Dictionary<string, string> data, TimeSpan patience, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var question = new DeviceCommand { AccountId = box.AccountId, DeviceId = box.Id, Type = type, Data = data, CreatedAt = now, ExpiresAt = now + patience };
        var answer = open.Expect(box.Id, question.Id);
        try
        {
            await sender.SendAsync(question, stop);
            return await answer.WaitAsync(patience, stop);
        }
        catch (TimeoutException) { return null; }
        finally { open.Forget(box.Id, question.Id); }
    }

    /// <summary>Demande à ce boîtier de ne plus lire cette machine. Son silence n'empêche rien.</summary>
    public Task ForgetAsync(Device box, string machine, CancellationToken stop) =>
        AskAsync(box, MachineTalk.Forget, new() { [MachineTalk.Device] = machine }, TimeSpan.FromSeconds(3), stop);
}
