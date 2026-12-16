namespace Glacier.Game.Ecs;

using System;
using System.Collections.Generic;
using System.Threading;

/// <summary>
/// Declarative builder for system stage, component read/write access masks, and ordering dependencies.
/// </summary>
public ref struct SystemAccessBuilder
{
    internal SystemStage StageValue;
    internal ComponentMask ReadMask;
    internal ComponentMask WriteMask;
    internal bool IsExclusive;
    internal readonly List<Type> BeforeTypes;
    internal readonly List<Type> AfterTypes;

    internal SystemAccessBuilder(List<Type> beforeTypes, List<Type> afterTypes)
    {
        StageValue = SystemStage.Update;
        ReadMask = ComponentMask.Empty;
        WriteMask = ComponentMask.Empty;
        IsExclusive = false;
        BeforeTypes = beforeTypes;
        AfterTypes = afterTypes;
    }

    public SystemAccessBuilder InStage(SystemStage stage)
    {
        StageValue = stage;
        return this;
    }

    public SystemAccessBuilder Reads<T>() where T : unmanaged
    {
        ReadMask = ReadMask.With(ComponentType<T>.Id);
        return this;
    }

    public SystemAccessBuilder Writes<T>() where T : unmanaged
    {
        WriteMask = WriteMask.With(ComponentType<T>.Id);
        return this;
    }

    public SystemAccessBuilder ExclusiveWorld()
    {
        IsExclusive = true;
        return this;
    }

    public SystemAccessBuilder Before<TSystem>() where TSystem : ISystem
    {
        BeforeTypes.Add(typeof(TSystem));
        return this;
    }

    public SystemAccessBuilder After<TSystem>() where TSystem : ISystem
    {
        AfterTypes.Add(typeof(TSystem));
        return this;
    }
}

/// <summary>
/// Parallel ECS system DAG scheduler grouping systems with disjoint component access into concurrent waves
/// with zero steady-state per-frame managed heap allocations.
/// </summary>
public sealed class SystemScheduler : IDisposable
{
    private sealed class Entry
    {
        public required ISystem System;
        public SystemStage Stage;
        public ComponentMask ReadMask;
        public ComponentMask WriteMask;
        public bool IsExclusive;
        public Type[] Before = Array.Empty<Type>();
        public Type[] After = Array.Empty<Type>();
    }

    private sealed class WaveWorkItem : IThreadPoolWorkItem
    {
        public ISystem System = null!;
        public World World = null!;
        public float DeltaTime;
        public SystemScheduler Scheduler = null!;
        public Exception? Error;

        public void Execute()
        {
            try
            {
                System.Update(World, DeltaTime);
            }
            catch (Exception ex)
            {
                Error = ex;
            }
            finally
            {
                if (Interlocked.Decrement(ref Scheduler._pendingWorkers) == 0)
                {
                    lock (Scheduler._waveLock)
                    {
                        Monitor.PulseAll(Scheduler._waveLock);
                    }
                }
            }
        }
    }

    private sealed class CompiledWave
    {
        public required ISystem[] Systems;
        public required WaveWorkItem[] WorkItems;
    }

    private readonly List<Entry> _entries = new();
    private readonly CompiledWave[][] _stageWaves = new CompiledWave[6][];
    private readonly object _waveLock = new();
    private int _pendingWorkers;
    private bool _dirty = true;
    private bool _disposed;

    public int SystemCount => _entries.Count;
    public bool EnableParallelExecution { get; set; } = true;

    public void Add(ISystem system)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(system);

        var before = new List<Type>();
        var after = new List<Type>();
        var builder = new SystemAccessBuilder(before, after);

        if (system is IScheduledSystem scheduled)
        {
            scheduled.Describe(ref builder);
        }
        else
        {
            // Legacy systems without declared access masks serialize safely on Update stage.
            builder.ExclusiveWorld();
        }

        _entries.Add(new Entry
        {
            System = system,
            Stage = builder.StageValue,
            ReadMask = builder.ReadMask,
            WriteMask = builder.WriteMask,
            IsExclusive = builder.IsExclusive,
            Before = before.Count > 0 ? before.ToArray() : Array.Empty<Type>(),
            After = after.Count > 0 ? after.ToArray() : Array.Empty<Type>()
        });
        _dirty = true;
    }

    public int GetWaveCount(SystemStage stage)
    {
        EnsureCompiled();
        return _stageWaves[(int)stage].Length;
    }

    public void RunAll(World world, float deltaTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureCompiled();

        for (int s = 0; s < _stageWaves.Length; s++)
        {
            RunStageCompiled(world, deltaTime, _stageWaves[s]);
        }
    }

    public void RunStage(World world, SystemStage stage, float deltaTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureCompiled();
        RunStageCompiled(world, deltaTime, _stageWaves[(int)stage]);
    }

    private void RunStageCompiled(World world, float deltaTime, CompiledWave[] waves)
    {
        for (int w = 0; w < waves.Length; w++)
        {
            var wave = waves[w];
            var systems = wave.Systems;
            if (systems.Length == 1 || !EnableParallelExecution)
            {
                for (int i = 0; i < systems.Length; i++)
                {
                    systems[i].Update(world, deltaTime);
                }
                continue;
            }

            int workerCount = systems.Length - 1;
            Volatile.Write(ref _pendingWorkers, workerCount);
            var items = wave.WorkItems;

            for (int i = 1; i < systems.Length; i++)
            {
                var item = items[i];
                item.World = world;
                item.DeltaTime = deltaTime;
                item.Scheduler = this;
                item.Error = null;
                ThreadPool.UnsafeQueueUserWorkItem(item, preferLocal: false);
            }

            Exception? inlineError = null;
            try
            {
                systems[0].Update(world, deltaTime);
            }
            catch (Exception ex)
            {
                inlineError = ex;
            }

            if (Volatile.Read(ref _pendingWorkers) > 0)
            {
                var spinner = new SpinWait();
                while (Volatile.Read(ref _pendingWorkers) > 0)
                {
                    if (!spinner.NextSpinWillYield)
                    {
                        spinner.SpinOnce();
                    }
                    else
                    {
                        lock (_waveLock)
                        {
                            if (Volatile.Read(ref _pendingWorkers) > 0)
                            {
                                Monitor.Wait(_waveLock);
                            }
                        }
                    }
                }
            }

            if (inlineError != null)
            {
                throw inlineError;
            }
            for (int i = 1; i < systems.Length; i++)
            {
                if (items[i].Error != null)
                {
                    throw items[i].Error!;
                }
            }
        }
    }

    public void EnsureCompiled()
    {
        if (!_dirty) return;

        for (int s = 0; s < _stageWaves.Length; s++)
        {
            var stage = (SystemStage)s;
            _stageWaves[s] = CompileStage(stage);
        }
        _dirty = false;
    }

    private CompiledWave[] CompileStage(SystemStage stage)
    {
        var stageEntries = new List<Entry>();
        for (int i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Stage == stage)
                stageEntries.Add(_entries[i]);
        }

        int n = stageEntries.Count;
        if (n == 0) return Array.Empty<CompiledWave>();

        var adj = new List<int>[n];
        var inDegree = new int[n];
        for (int i = 0; i < n; i++) adj[i] = new List<int>();

        // 1. Explicit Before/After ordering edges
        for (int i = 0; i < n; i++)
        {
            var e = stageEntries[i];
            for (int b = 0; b < e.Before.Length; b++)
            {
                Type targetType = e.Before[b];
                for (int j = 0; j < n; j++)
                {
                    if (i != j && stageEntries[j].System.GetType() == targetType)
                    {
                        AddEdge(adj, inDegree, i, j);
                    }
                }
            }
            for (int a = 0; a < e.After.Length; a++)
            {
                Type depType = e.After[a];
                for (int j = 0; j < n; j++)
                {
                    if (i != j && stageEntries[j].System.GetType() == depType)
                    {
                        AddEdge(adj, inDegree, j, i);
                    }
                }
            }
        }

        // 2. Data-hazard ordering edges preserving registration order for conflicting pairs
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                if (Conflicts(stageEntries[i], stageEntries[j]) && !HasPath(adj, j, i, n))
                {
                    AddEdge(adj, inDegree, i, j);
                }
            }
        }

        // 3. Kahn's level-order topological wave grouping
        var waves = new List<CompiledWave>();
        var currentWave = new List<int>();
        for (int i = 0; i < n; i++)
        {
            if (inDegree[i] == 0) currentWave.Add(i);
        }

        int processed = 0;
        while (currentWave.Count > 0)
        {
            var nextWave = new List<int>();
            var waveSystems = new ISystem[currentWave.Count];
            var workItems = new WaveWorkItem[currentWave.Count];

            for (int k = 0; k < currentWave.Count; k++)
            {
                int idx = currentWave[k];
                processed++;
                var sys = stageEntries[idx].System;
                waveSystems[k] = sys;
                workItems[k] = new WaveWorkItem { System = sys };

                var edges = adj[idx];
                for (int e = 0; e < edges.Count; e++)
                {
                    int to = edges[e];
                    if (--inDegree[to] == 0)
                    {
                        nextWave.Add(to);
                    }
                }
            }

            waves.Add(new CompiledWave { Systems = waveSystems, WorkItems = workItems });
            currentWave = nextWave;
        }

        if (processed != n)
        {
            throw new InvalidOperationException($"Cyclic dependency detected in ECS SystemScheduler stage {stage}.");
        }

        return waves.ToArray();
    }

    private static bool Conflicts(Entry a, Entry b)
    {
        if (a.IsExclusive || b.IsExclusive) return true;
        if (a.WriteMask.Overlaps(b.WriteMask)) return true;
        if (a.WriteMask.Overlaps(b.ReadMask)) return true;
        if (b.WriteMask.Overlaps(a.ReadMask)) return true;
        return false;
    }

    private static void AddEdge(List<int>[] adj, int[] inDegree, int from, int to)
    {
        var list = adj[from];
        if (!list.Contains(to))
        {
            list.Add(to);
            inDegree[to]++;
        }
    }

    private static bool HasPath(List<int>[] adj, int src, int dst, int n)
    {
        Span<bool> visited = stackalloc bool[n <= 256 ? n : 0];
        bool[]? heapVisited = n > 256 ? new bool[n] : null;
        Span<bool> vis = n <= 256 ? visited : heapVisited;
        var queue = new Queue<int>();
        queue.Enqueue(src);
        vis[src] = true;
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            if (cur == dst) return true;
            foreach (int nxt in adj[cur])
            {
                if (!vis[nxt])
                {
                    vis[nxt] = true;
                    queue.Enqueue(nxt);
                }
            }
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}
