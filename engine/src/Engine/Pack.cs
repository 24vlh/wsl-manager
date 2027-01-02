using System.IO.Compression;
using System.Security.Cryptography;
using System.Threading.Channels;

namespace WslManager;

/// <summary>
/// Compresses with all processors into one ordinary gzip file: each block is a gzip part of its own, and every gzip program reads them one after the other.
/// So a backup can also be opened without this application. It counts and hashes what comes in and what goes out.
/// </summary>
public sealed class Pack : Stream
{
    private const int Block = 4 << 20;
    private readonly Channel<Task<byte[]>> line;
    private readonly Task writer;
    private readonly CancellationTokenSource broken = new();
    private readonly IncrementalHash inside = IncrementalHash.CreateHash(HashAlgorithmName.SHA256), outside = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly Action<long>? progress;
    private byte[] block = new byte[Block];
    private int filled;
    // It ends without Finish, for example because the person stopped. What still waits is not written any more.
    private volatile bool isLeft;

    public long BytesIn { get; private set; }
    public long BytesOut { get; private set; }

    public Pack(Stream target, Action<long>? progress = null)
    {
        this.progress = progress;
        line = Channel.CreateBounded<Task<byte[]>>(new BoundedChannelOptions(Math.Clamp(Environment.ProcessorCount, 2, 16)) { SingleReader = true, SingleWriter = true });
        writer = Task.Run(async () =>
        {
            try
            {
                await foreach (var part in line.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    byte[] ready = await part.ConfigureAwait(false);
                    if (isLeft) continue;
                    outside.AppendData(ready);
                    await target.WriteAsync(ready).ConfigureAwait(false);
                    BytesOut += ready.Length;
                }
            }
            catch { broken.Cancel(); throw; }
        });
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken stop = default)
    {
        inside.AppendData(data.Span);
        BytesIn += data.Length;
        while (data.Length > 0)
        {
            int part = Math.Min(data.Length, Block - filled);
            data[..part].CopyTo(block.AsMemory(filled));
            filled += part;
            data = data[part..];
            if (filled == Block) await Send(stop).ConfigureAwait(false);
        }
        progress?.Invoke(BytesIn);
    }

    private async Task Send(CancellationToken stop)
    {
        var (full, size) = (block, filled);
        (block, filled) = (new byte[Block], 0);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(stop, broken.Token);
        try
        {
            await line.Writer.WriteAsync(Task.Run(() =>
            {
                using var small = new MemoryStream(size / 2);
                using (var zip = new GZipStream(small, CompressionLevel.Fastest, true)) zip.Write(full, 0, size);
                return small.ToArray();
            }), both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (broken.IsCancellationRequested) { await writer.ConfigureAwait(false); }
    }

    /// <summary>Everything is written. Gives back the SHA-256 of the files inside and of the packed file.</summary>
    public async Task<(string Inside, string Outside)> Finish(CancellationToken stop)
    {
        if (filled > 0 || BytesIn == 0) await Send(stop).ConfigureAwait(false);
        line.Writer.Complete();
        await writer.ConfigureAwait(false);
        return (Convert.ToHexStringLower(inside.GetHashAndReset()), Convert.ToHexStringLower(outside.GetHashAndReset()));
    }

    // How the archives begin that WSL can unpack: gzip, xz, zstd and bzip2. A plain one says "ustar" a little later.
    private static readonly byte[] Gzip = [0x1F, 0x8B];
    private static readonly byte[][] Others = [[0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00], [0x28, 0xB5, 0x2F, 0xFD], "BZh"u8.ToArray()];

    private static byte[] Beginning(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] first = new byte[262];
        return first[..file.ReadAtLeast(first, first.Length, false)];
    }

    /// <summary>The file is an archive that can hold a Linux, also one that another program made. Its name does not count.</summary>
    public static bool IsArchive(string path) => Beginning(path) is var first &&
        (first.AsSpan().StartsWith(Gzip) || Others.Any(other => first.AsSpan().StartsWith(other)) || first.Length == 262 && first.AsSpan(257).SequenceEqual("ustar"u8));

    /// <summary>This application can look into it: plain, or packed with gzip.</summary>
    internal static bool CanOpen(string path) => Beginning(path) is var first && !Others.Any(other => first.AsSpan().StartsWith(other));

    /// <summary>The files in an archive as WSL wants them. This application unpacks its own kind, so that it can check it. WSL unpacks the others itself.</summary>
    internal static Stream Open(string path, Stream file) => Beginning(path).AsSpan().StartsWith(Gzip) ? new GZipStream(file, CompressionMode.Decompress) : file;

    /// <summary>Open a packed file for reading from its beginning to its end. Unpacking asks for 8 KB at a time. Without this room Windows reads each of them by itself, which is fifty times slower.</summary>
    public static FileStream Read(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);

    /// <summary>Read a packed file to its end and give back the SHA-256 of both. A damaged one throws, also one whose archive has no end.</summary>
    public static async Task<(string Inside, string Outside, Tar Files)> Check(string path, Action<long>? progress, CancellationToken stop)
    {
        using var file = new Counted(Read(path));
        using var files = new Counted(new GZipStream(file, CompressionMode.Decompress));
        var tar = new Tar(Tar.AboutLinux);
        byte[] buffer = new byte[1 << 20];
        try
        {
            for (int read; (read = await files.ReadAsync(buffer, stop).ConfigureAwait(false)) > 0; progress?.Invoke(file.Bytes)) tar.Feed(buffer.AsSpan(0, read));
        }
        catch (InvalidDataException error) { throw new Problem(Problem.BackupDamaged, error.Message, ("file", path)); }
        await file.Rest(stop).ConfigureAwait(false);
        if (!tar.IsWhole) throw new Problem(Problem.BackupDamaged, "The archive has no end", ("file", path));
        return (files.Hash(), file.Hash(), tar);
    }

    public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken stop) => WriteAsync(buffer.AsMemory(offset, count), stop).AsTask();
    public override void Flush() { }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>When this is over nothing is written any more, so the file can be closed.</summary>
    public override async ValueTask DisposeAsync()
    {
        isLeft = true;
        line.Writer.TryComplete();
        // A drive that broke has said so already to the one who wrote. After a stop nobody needs its words.
        await writer.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await base.DisposeAsync().ConfigureAwait(false);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !writer.IsCompleted) DisposeAsync().AsTask().GetAwaiter().GetResult();
        base.Dispose(disposing);
    }
}

/// <summary>Reads another stream, counts its bytes and hashes them on the way.</summary>
public sealed class Counted(Stream from, Action<long>? progress = null) : Stream
{
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    public long Bytes { get; private set; }
    /// <summary>The end was reached, so the hash is that of everything.</summary>
    public bool IsWhole { get; private set; }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
    {
        int read = await from.ReadAsync(buffer, stop).ConfigureAwait(false);
        return Take(buffer.Span[..read], buffer.Length);
    }
    public override int Read(byte[] buffer, int offset, int count) => Take(buffer.AsSpan(offset, from.Read(buffer, offset, count)), count);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken stop) => ReadAsync(buffer.AsMemory(offset, count), stop).AsTask();

    private int Take(ReadOnlySpan<byte> read, int asked)
    {
        if (read.Length == 0 && asked > 0) IsWhole = true;
        hash.AppendData(read);
        Bytes += read.Length;
        progress?.Invoke(Bytes);
        return read.Length;
    }

    public async Task Rest(CancellationToken stop)
    {
        byte[] buffer = new byte[1 << 16];
        while (await ReadAsync(buffer, stop).ConfigureAwait(false) > 0) { }
    }
    public string Hash() => Convert.ToHexStringLower(hash.GetHashAndReset());

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => Bytes; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) from.Dispose(); base.Dispose(disposing); }
}
