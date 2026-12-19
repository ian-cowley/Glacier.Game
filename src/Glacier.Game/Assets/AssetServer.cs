namespace Glacier.Game.Assets;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Glacier.Game.Audio;
using Glacier.Game.Rendering;

public enum AssetKind : byte
{
    Texture = 0,
    AudioClip = 1,
    RawBytes = 2
}

/// <summary>
/// Generational asset handle eliminating stale-slot references after asset unload/reload.
/// </summary>
public readonly record struct AssetHandle<T>(int Id, uint Generation) where T : class
{
    public bool IsValid => Id >= 0 && Generation != 0;
    public static AssetHandle<T> Invalid => new(-1, 0);
}

/// <summary>
/// Managed asset registry with generational handles, pure C# codec loading (PNG, JPEG, WAV, raw),
/// and optional debounced <see cref="FileSystemWatcher"/> hot-reloading applied safely on main-thread <see cref="PollHotReloads"/>.
/// </summary>
public sealed class AssetServer : IDisposable
{
    private sealed class AssetRecord
    {
        public string? Path;
        public AssetKind Kind;
        public SamplerDesc Sampler;
        public uint Generation = 1;
        public uint Version;
        public object? Value;
        public long LastWriteTicksUtc;
        public long DirtyTimestampTicks;
    }

    private readonly List<AssetRecord> _records = new();
    private readonly Stack<int> _freeSlots = new();
    private readonly Dictionary<string, int> _pathToSlot = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<int> _pendingReloadSlots = new();
    private readonly object _gate = new();
    private bool _hotReloadEnabled;
    private bool _disposed;

    public TimeSpan HotReloadDebounce { get; set; } = TimeSpan.FromMilliseconds(50);

    public event Action<string, AssetKind, uint>? AssetReloaded;

    public AssetHandle<Texture2D> LoadTexture(string filePath, SamplerDesc sampler = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);

        lock (_gate)
        {
            if (_pathToSlot.TryGetValue(fullPath, out int existingSlot))
            {
                var rec = _records[existingSlot];
                if (rec.Kind == AssetKind.Texture && rec.Value is Texture2D)
                    return new AssetHandle<Texture2D>(existingSlot, rec.Generation);
            }

            Texture2D tex = DecodeTextureFromFile(fullPath, sampler);
            return RegisterAssetLocked<Texture2D>(fullPath, AssetKind.Texture, tex, sampler);
        }
    }

    public AssetHandle<AudioClip> LoadAudio(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);

        lock (_gate)
        {
            if (_pathToSlot.TryGetValue(fullPath, out int existingSlot))
            {
                var rec = _records[existingSlot];
                if (rec.Kind == AssetKind.AudioClip && rec.Value is AudioClip)
                    return new AssetHandle<AudioClip>(existingSlot, rec.Generation);
            }

            AudioClip clip = WavDecoder.DecodeFile(fullPath);
            return RegisterAssetLocked<AudioClip>(fullPath, AssetKind.AudioClip, clip, default);
        }
    }

    public AssetHandle<byte[]> LoadRawBytes(string filePath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);

        lock (_gate)
        {
            if (_pathToSlot.TryGetValue(fullPath, out int existingSlot))
            {
                var rec = _records[existingSlot];
                if (rec.Kind == AssetKind.RawBytes && rec.Value is byte[])
                    return new AssetHandle<byte[]>(existingSlot, rec.Generation);
            }

            byte[] data = File.ReadAllBytes(fullPath);
            return RegisterAssetLocked<byte[]>(fullPath, AssetKind.RawBytes, data, default);
        }
    }

    private AssetHandle<T> RegisterAssetLocked<T>(string fullPath, AssetKind kind, T value, SamplerDesc sampler)
        where T : class
    {
        int slot;
        AssetRecord rec;
        if (_freeSlots.Count > 0)
        {
            slot = _freeSlots.Pop();
            rec = _records[slot];
        }
        else
        {
            slot = _records.Count;
            rec = new AssetRecord();
            _records.Add(rec);
        }

        rec.Path = fullPath;
        rec.Kind = kind;
        rec.Sampler = sampler;
        rec.Value = value;
        rec.Version = 1;
        rec.LastWriteTicksUtc = File.Exists(fullPath) ? File.GetLastWriteTimeUtc(fullPath).Ticks : 0;
        rec.DirtyTimestampTicks = 0;

        _pathToSlot[fullPath] = slot;
        if (_hotReloadEnabled)
        {
            EnsureWatcherLocked(Path.GetDirectoryName(fullPath));
        }

        return new AssetHandle<T>(slot, rec.Generation);
    }

    public T? Get<T>(AssetHandle<T> handle) where T : class
    {
        if (_disposed || !handle.IsValid) return null;
        lock (_gate)
        {
            if ((uint)handle.Id >= (uint)_records.Count) return null;
            var rec = _records[handle.Id];
            if (rec.Generation != handle.Generation) return null;
            return rec.Value as T;
        }
    }

    public uint GetVersion<T>(AssetHandle<T> handle) where T : class
    {
        if (_disposed || !handle.IsValid) return 0;
        lock (_gate)
        {
            if ((uint)handle.Id >= (uint)_records.Count) return 0;
            var rec = _records[handle.Id];
            return rec.Generation == handle.Generation ? rec.Version : 0;
        }
    }

    public bool Unload<T>(AssetHandle<T> handle) where T : class
    {
        if (_disposed || !handle.IsValid) return false;
        lock (_gate)
        {
            if ((uint)handle.Id >= (uint)_records.Count) return false;
            var rec = _records[handle.Id];
            if (rec.Generation != handle.Generation) return false;

            if (rec.Path != null) _pathToSlot.Remove(rec.Path);
            if (rec.Value is IDisposable disp) disp.Dispose();

            rec.Path = null;
            rec.Value = null;
            rec.Version = 0;
            rec.Generation++;
            if (rec.Generation == 0) rec.Generation = 1;
            _freeSlots.Push(handle.Id);
            return true;
        }
    }

    public void EnableHotReload(bool enabled = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            if (_hotReloadEnabled == enabled) return;
            _hotReloadEnabled = enabled;
            if (enabled)
            {
                for (int i = 0; i < _records.Count; i++)
                {
                    if (_records[i].Path != null)
                        EnsureWatcherLocked(Path.GetDirectoryName(_records[i].Path));
                }
            }
            else
            {
                foreach (var w in _watchers.Values)
                    w.Dispose();
                _watchers.Clear();
            }
        }
    }

    /// <summary>
    /// Applies any queued debounced file modifications on the calling thread and returns how many assets reloaded.
    /// Safe to invoke every frame in <see cref="Core.GameEngine.Step(float)"/> with zero allocation when idle.
    /// </summary>
    public int PollHotReloads()
    {
        if (_disposed || _pendingReloadSlots.IsEmpty) return 0;

        int reloaded = 0;
        long nowTicks = DateTime.UtcNow.Ticks;
        long debounceTicks = HotReloadDebounce.Ticks;

        int maxToInspect = _pendingReloadSlots.Count;
        for (int i = 0; i < maxToInspect; i++)
        {
            if (!_pendingReloadSlots.TryDequeue(out int slot)) break;

            string? path = null;
            AssetKind kind = AssetKind.RawBytes;
            SamplerDesc sampler = default;
            bool shouldRequeue = false;
            uint newVersion = 0;
            uint generation = 0;

            lock (_gate)
            {
                if ((uint)slot >= (uint)_records.Count) continue;
                var rec = _records[slot];
                if (rec.Path == null || rec.Value == null) continue;

                long dirtyAt = Volatile.Read(ref rec.DirtyTimestampTicks);
                if (dirtyAt == 0) continue;

                if (nowTicks - dirtyAt < debounceTicks)
                {
                    shouldRequeue = true;
                }
                else
                {
                    path = rec.Path;
                    kind = rec.Kind;
                    sampler = rec.Sampler;
                    generation = rec.Generation;
                }
            }

            if (shouldRequeue)
            {
                _pendingReloadSlots.Enqueue(slot);
                continue;
            }

            if (path == null || !File.Exists(path)) continue;

            try
            {
                object newAsset = kind switch
                {
                    AssetKind.Texture => DecodeTextureFromFile(path, sampler),
                    AssetKind.AudioClip => WavDecoder.DecodeFile(path),
                    _ => File.ReadAllBytes(path)
                };

                object? oldAsset = null;
                lock (_gate)
                {
                    var rec = _records[slot];
                    if (rec.Generation != generation || rec.Path != path)
                    {
                        if (newAsset is IDisposable d) d.Dispose();
                        continue;
                    }

                    oldAsset = rec.Value;
                    rec.Value = newAsset;
                    rec.Version++;
                    newVersion = rec.Version;
                    rec.LastWriteTicksUtc = File.GetLastWriteTimeUtc(path).Ticks;
                    Volatile.Write(ref rec.DirtyTimestampTicks, 0);
                }

                if (oldAsset is IDisposable oldDisp) oldDisp.Dispose();
                reloaded++;
                AssetReloaded?.Invoke(path, kind, newVersion);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // File still locked or partially written — retry next frame
                _pendingReloadSlots.Enqueue(slot);
            }
        }

        return reloaded;
    }

    private void EnsureWatcherLocked(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return;
        if (_watchers.ContainsKey(directory)) return;

        var watcher = new FileSystemWatcher(directory)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true
        };

        watcher.Changed += OnFileEvent;
        watcher.Created += OnFileEvent;
        watcher.Renamed += OnFileRenamed;
        _watchers[directory] = watcher;
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e) => HandleWatchedPath(e.FullPath);
    private void OnFileEvent(object sender, FileSystemEventArgs e) => HandleWatchedPath(e.FullPath);

    private void HandleWatchedPath(string fullPath)
    {
        if (_disposed || string.IsNullOrWhiteSpace(fullPath)) return;
        string normalized = Path.GetFullPath(fullPath);

        lock (_gate)
        {
            if (!_pathToSlot.TryGetValue(normalized, out int slot)) return;
            var rec = _records[slot];
            bool wasZero = Volatile.Read(ref rec.DirtyTimestampTicks) == 0;
            Volatile.Write(ref rec.DirtyTimestampTicks, DateTime.UtcNow.Ticks);
            if (wasZero) _pendingReloadSlots.Enqueue(slot);
        }
    }

    private static Texture2D DecodeTextureFromFile(string path, SamplerDesc sampler)
    {
        string ext = Path.GetExtension(path);
        byte[] bytes = File.ReadAllBytes(path);
        if (ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            return Texture2D.FromJpeg(bytes, sampler);

        return Texture2D.FromPng(bytes, sampler);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate)
        {
            foreach (var w in _watchers.Values)
                w.Dispose();
            _watchers.Clear();

            for (int i = 0; i < _records.Count; i++)
            {
                if (_records[i].Value is IDisposable d)
                    d.Dispose();
                _records[i].Value = null;
            }
            _records.Clear();
            _pathToSlot.Clear();
        }
    }
}
