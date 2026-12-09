namespace HtpcPlayer.Core.Local;

/// <summary>
/// A song read whole into memory in the background, playable from its first moment: reads wait only for the part they
/// need, so a large file (a long hi-res FLAC) starts at once instead of after the whole read. Kept in 1 MB pieces, so a
/// big song never needs one huge block of memory, and the pieces go as soon as the song is done with.
/// </summary>
public sealed class PreloadStream : Stream
{
    private const int Piece = 1 << 20;

    private readonly string path;
    private readonly long length;
    private readonly byte[]?[] pieces;
    private readonly object gate = new();
    private readonly CancellationTokenSource stop = new();
    private long loaded;          // bytes read from the drive so far (from the start)
    private Exception? failed;
    private long position;
    private bool disposed;

    public PreloadStream(string path)
    {
        this.path = path;
        length = new FileInfo(path).Length;
        pieces = new byte[(int)((length + Piece - 1) / Piece)][];
        _ = Task.Run(Load);
    }

    private void Load()
    {
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Piece, FileOptions.SequentialScan);
            for (int i = 0; i < pieces.Length; i++)
            {
                if (stop.IsCancellationRequested) return;
                int size = (int)Math.Min(Piece, length - (long)i * Piece);
                byte[] buffer = new byte[size];
                int got = 0;
                while (got < size)
                {
                    int n = file.Read(buffer, got, size - got);
                    if (n <= 0) throw new EndOfStreamException();
                    got += n;
                }
                lock (gate)
                {
                    if (disposed) return;
                    pieces[i] = buffer;
                    loaded += size;
                    Monitor.PulseAll(gate);
                }
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                failed = ex;
                Monitor.PulseAll(gate);
            }
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => position; set => position = Math.Clamp(value, 0, length); }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (count <= 0 || position >= length) return 0;
        count = (int)Math.Min(count, length - position);
        lock (gate)
        {
            // (waits only until the part asked for has arrived; a read that failed falls back to the file itself)
            // (a read far past what's loaded — VLC looking at the end of the file for its tags or seek table, or a jump
            // ahead — is read straight from the file instead of waiting for everything before it)
            if (!disposed && position > loaded + 2L * Piece) return ReadDirect(buffer, offset, count);
            long waitedFrom = Environment.TickCount64;
            while (!disposed && failed == null && loaded < Math.Min(length, position + count))
            {
                if (Environment.TickCount64 - waitedFrom > 400) return ReadDirect(buffer, offset, count);   // (a slow drive: no stall)
                Monitor.Wait(gate, 50);
            }
            if (disposed) return 0;
            if (failed != null && loaded < position + count) return ReadDirect(buffer, offset, count);
            int done = 0;
            while (done < count)
            {
                long at = position + done;
                int index = (int)(at / Piece), within = (int)(at % Piece);
                byte[] piece = pieces[index]!;
                int n = Math.Min(count - done, piece.Length - within);
                Buffer.BlockCopy(piece, within, buffer, offset + done, n);
                done += n;
            }
            position += done;
            return done;
        }
    }

    private int ReadDirect(byte[] buffer, int offset, int count)
    {
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Position = position;
            int n = file.Read(buffer, offset, count);
            position += n;
            return n;
        }
        catch { return 0; }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => position + offset,
            _ => length + offset,
        };
        return position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        lock (gate)
        {
            if (!disposed)
            {
                disposed = true;
                stop.Cancel();
                Array.Clear(pieces);
                Monitor.PulseAll(gate);
            }
        }
        base.Dispose(disposing);
    }
}
