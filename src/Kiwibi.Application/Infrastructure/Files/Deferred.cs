namespace Kiwibi.Application.Infrastructure.Files;

/// <summary>
/// ZipArchive termine chaque fichier par une écriture bloquante, que le serveur refuse. Ces quelques octets
/// attendent ici et partent avec l'écriture suivante.
/// </summary>
internal sealed class Deferred(Stream output) : Stream
{
    private readonly MemoryStream _waiting = new();

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() { }
    public override void Write(byte[] buffer, int offset, int count) => _waiting.Write(buffer, offset, count);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken stop) =>
        WriteAsync(buffer.AsMemory(offset, count), stop).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken stop = default)
    {
        await SendAsync(stop);
        await output.WriteAsync(buffer, stop);
    }

    public override async Task FlushAsync(CancellationToken stop)
    {
        await SendAsync(stop);
        await output.FlushAsync(stop);
    }

    private async ValueTask SendAsync(CancellationToken stop)
    {
        if (_waiting.Length == 0) return;
        await output.WriteAsync(_waiting.GetBuffer().AsMemory(0, (int)_waiting.Length), stop);
        _waiting.SetLength(0);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
