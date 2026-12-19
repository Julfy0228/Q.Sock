namespace Q.Sock.Server.Services;

// Read a small header first, then fetch only the blocks needed by the requested range.
internal sealed class ObjectStream(long size, Func<long, int, CancellationToken, Task<byte[]>> read) : Stream
{
    private const int Header = 65536, Block = 1024 * 1024;
    public override long Length => size;
    public override long Position { get; set; }
    public override bool CanSeek => true;
    public override bool CanRead => true;
    public override bool CanWrite => false;
    public override long Seek(long offset, SeekOrigin origin)
    {
        var next = checked(offset + (origin switch {
            SeekOrigin.Begin => 0, SeekOrigin.Current => Position, SeekOrigin.End => Length,
            _ => throw new ArgumentOutOfRangeException(nameof(origin))
        }));
        if (next < 0) throw new IOException();
        return Position = next;
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (Position >= size || buffer.IsEmpty) return 0;
        var start = Position < Header ? 0 : Header + (Position - Header) / Block * Block;
        var data = await read(start, (int)Math.Min(size - start, start == 0 ? Header : Block), ct);
        var offset = (int)(Position - start);
        var n = Math.Min(buffer.Length, data.Length - offset);
        data.AsMemory(offset, n).CopyTo(buffer);
        Position += n;
        return n;
    }
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
