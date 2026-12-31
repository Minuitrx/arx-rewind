using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Arx.Core.Replay;

public interface ISegmentStorage : IDisposable
{
    string Description { get; }
    Segment Create(EpochInfo epoch);
}

/// <summary>Segments en fichiers. La mémoire du processus ne contient qu'un petit tampon d'écriture.</summary>
public sealed class DiskSegmentStorage : ISegmentStorage
{
    public const string Extension = ".arxseg";
    private const int WriteBufferBytes = 256 * 1024;
    private readonly ConcurrentBag<byte[]> _writeBuffers = [];
    private long _sequence;

    public DiskSegmentStorage(string directory)
    {
        Directory = directory;
        System.IO.Directory.CreateDirectory(directory);
    }

    public string Directory { get; }
    public string Description => $"disque ({Directory})";

    public Segment Create(EpochInfo epoch)
    {
        long number = Interlocked.Increment(ref _sequence);
        string path = Path.Combine(Directory, $"{epoch.Id:N}-{number:D6}{Extension}");
        return new DiskSegment(this, epoch, path);
    }

    public static Segment OpenExisting(string path) => DiskSegment.Open(path);

    /// <summary>Supprime les segments abandonnés, sauf ceux qu'une sauvegarde interrompue réclame encore.</summary>
    public int DeleteOrphans(IReadOnlySet<string> keep)
    {
        int deleted = 0;
        foreach (string file in System.IO.Directory.EnumerateFiles(Directory, "*" + Extension))
        {
            if (keep.Contains(Path.GetFullPath(file))) continue;
            try
            {
                File.Delete(file);
                deleted++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Util.Log.Warn("buffer", $"Segment impossible à supprimer : {Path.GetFileName(file)} ({e.Message})");
            }
        }
        return deleted;
    }

    public void Dispose() { }

    private sealed class DiskSegment : Segment
    {
        private readonly DiskSegmentStorage? _owner;
        private readonly string _path;
        private readonly SafeFileHandle _handle;
        private byte[]? _pending;
        private int _pendingLength;
        private long _written;

        public DiskSegment(DiskSegmentStorage owner, EpochInfo epoch, string path) : base(epoch)
        {
            _owner = owner;
            _path = path;
            _handle = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
            try
            {
                if (OperatingSystem.IsWindows()) File.SetAttributes(_handle, FileAttributes.Temporary);
                _pending = owner._writeBuffers.TryTake(out byte[]? buffer) ? buffer : new byte[WriteBufferBytes];
                WriteFileHeader();
            }
            catch
            {
                _handle.Dispose();
                TryDelete(path);
                throw;
            }
        }

        private DiskSegment(EpochInfo epoch, string path, SafeFileHandle handle) : base(epoch)
        {
            _path = path;
            _handle = handle;
        }

        public override string FilePath => _path;

        public static DiskSegment Open(string path)
        {
            // Partage complet : Windows refuserait l'ouverture si l'ancien propriétaire tient encore le fichier.
            var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try
            {
                var epoch = ReadFileHeader((offset, target) => RandomAccess.Read(handle, target, offset), out int header);
                var segment = new DiskSegment(epoch, path, handle);
                segment.Reindex(header, RandomAccess.GetLength(handle));
                return segment;
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        protected override void WriteCore(ReadOnlySpan<byte> data)
        {
            byte[] pending = _pending ?? throw new InvalidOperationException("Segment en lecture seule.");
            if (_pendingLength + data.Length > pending.Length) Flush();
            if (data.Length >= pending.Length)
            {
                RandomAccess.Write(_handle, data, _written);
                _written += data.Length;
                return;
            }
            data.CopyTo(pending.AsSpan(_pendingLength));
            _pendingLength += data.Length;
        }

        private void Flush()
        {
            if (_pendingLength == 0) return;
            RandomAccess.Write(_handle, _pending.AsSpan(0, _pendingLength), _written);
            _written += _pendingLength;
            _pendingLength = 0;
        }

        protected override long MakeReadable()
        {
            if (_pending is null) return long.MaxValue;
            try { Flush(); }
            catch (IOException e) { Util.Log.Warn("buffer", $"Fin de segment non écrite : {e.Message}"); }
            return _written;
        }

        protected override void SealCore()
        {
            if (_pending is null) return;
            Flush();
            ReturnWriteBuffer();
        }

        private void ReturnWriteBuffer()
        {
            if (_pending is null) return;
            _owner?._writeBuffers.Add(_pending);
            _pending = null;
            _pendingLength = 0;
        }

        protected override int ReadCore(long offset, Span<byte> target) => RandomAccess.Read(_handle, target, offset);

        protected override void Release()
        {
            _handle.Dispose();
            ReturnWriteBuffer();
            TryDelete(_path);
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>Segments en mémoire native, découpés en blocs recyclés pour éviter la fragmentation.</summary>
public sealed unsafe class MemorySegmentStorage : ISegmentStorage
{
    private const int BlockBytes = 1024 * 1024;
    private const int MaxSpareBlocks = 8;
    private readonly ConcurrentBag<nint> _spare = [];
    private int _spareCount;
    private long _allocated;

    public string Description => "mémoire vive";
    public long AllocatedBytes => Interlocked.Read(ref _allocated);

    public Segment Create(EpochInfo epoch) => new MemorySegment(this, epoch);

    private nint RentBlock()
    {
        if (_spare.TryTake(out nint block))
        {
            Interlocked.Decrement(ref _spareCount);
            return block;
        }
        Interlocked.Add(ref _allocated, BlockBytes);
        return (nint)NativeMemory.Alloc(BlockBytes);
    }

    private void ReturnBlock(nint block)
    {
        if (Interlocked.Increment(ref _spareCount) <= MaxSpareBlocks)
        {
            _spare.Add(block);
            return;
        }
        Interlocked.Decrement(ref _spareCount);
        Interlocked.Add(ref _allocated, -BlockBytes);
        NativeMemory.Free((void*)block);
    }

    public void Dispose()
    {
        while (_spare.TryTake(out nint block))
        {
            Interlocked.Decrement(ref _spareCount);
            Interlocked.Add(ref _allocated, -BlockBytes);
            NativeMemory.Free((void*)block);
        }
    }

    private sealed class MemorySegment : Segment
    {
        private readonly MemorySegmentStorage _owner;
        private readonly Lock _blocksGate = new();
        private readonly List<nint> _blocks = [];
        private long _written;

        public MemorySegment(MemorySegmentStorage owner, EpochInfo epoch) : base(epoch)
        {
            _owner = owner;
            WriteFileHeader();
        }

        protected override void WriteCore(ReadOnlySpan<byte> data)
        {
            while (data.Length > 0)
            {
                int inBlock = (int)(_written % BlockBytes);
                nint block;
                lock (_blocksGate)
                {
                    if (inBlock == 0) _blocks.Add(_owner.RentBlock());
                    block = _blocks[^1];
                }
                int count = Math.Min(data.Length, BlockBytes - inBlock);
                data[..count].CopyTo(new Span<byte>((byte*)block + inBlock, count));
                _written += count;
                data = data[count..];
            }
        }

        protected override int ReadCore(long offset, Span<byte> target)
        {
            int inBlock = (int)(offset % BlockBytes);
            int count = Math.Min(target.Length, BlockBytes - inBlock);
            nint block;
            lock (_blocksGate)
            {
                int index = (int)(offset / BlockBytes);
                if (index >= _blocks.Count) return 0;
                block = _blocks[index];
            }
            new ReadOnlySpan<byte>((byte*)block + inBlock, count).CopyTo(target);
            return count;
        }

        protected override void Release()
        {
            lock (_blocksGate)
            {
                foreach (nint block in _blocks) _owner.ReturnBlock(block);
                _blocks.Clear();
            }
        }
    }
}
