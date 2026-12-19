namespace Glacier.Game.Ecs;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// Unmanaged, zero-GC-allocation command stream for recording structural ECS mutations
/// (spawn, destroy, add/set/remove components) during parallel or sequential iteration
/// and replaying them deterministically at a synchronization point.
/// </summary>
public sealed unsafe class EntityCommandBuffer : IDisposable
{
    private enum CommandKind : byte
    {
        DestroyEntity = 1,
        SetComponent = 2,
        RemoveComponent = 3,
        CreateEntity1 = 4,
        CreateEntity2 = 5,
        CreateEntity3 = 6,
        CreateEntity4 = 7
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommandHeader
    {
        public CommandKind Kind;
        public int PayloadBytes;
        public Entity Entity;
        public nint FnPtr1;
        public nint FnPtr2;
        public nint FnPtr3;
        public nint FnPtr4;
        public int Size1;
        public int Size2;
        public int Size3;
        public int Size4;
    }

    private static class ComponentTrampoline<T> where T : unmanaged
    {
        public static readonly nint SetPtr = (nint)(delegate*<World, Entity, byte*, void>)&Set;
        public static readonly nint RemovePtr = (nint)(delegate*<World, Entity, void>)&Remove;
        public static readonly nint Create1Ptr = (nint)(delegate*<World, byte*, Entity>)&Create1;

        private static void Set(World world, Entity entity, byte* data)
        {
            if (!world.IsAlive(entity)) return;
            T value = Unsafe.ReadUnaligned<T>(data);
            world.SetComponent(entity, in value);
        }

        private static void Remove(World world, Entity entity)
        {
            if (!world.IsAlive(entity)) return;
            world.RemoveComponent<T>(entity);
        }

        private static Entity Create1(World world, byte* data)
        {
            Entity e = world.CreateEntity();
            T value = Unsafe.ReadUnaligned<T>(data);
            world.SetComponent(e, in value);
            return e;
        }
    }

    private static class PairTrampoline<T1, T2>
        where T1 : unmanaged
        where T2 : unmanaged
    {
        public static readonly nint CreatePtr = (nint)(delegate*<World, byte*, Entity>)&Create;

        private static Entity Create(World world, byte* data)
        {
            T1 c1 = Unsafe.ReadUnaligned<T1>(data);
            T2 c2 = Unsafe.ReadUnaligned<T2>(data + sizeof(T1));
            return world.CreateEntity(in c1, in c2);
        }
    }

    private static class TripleTrampoline<T1, T2, T3>
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
    {
        public static readonly nint CreatePtr = (nint)(delegate*<World, byte*, Entity>)&Create;

        private static Entity Create(World world, byte* data)
        {
            T1 c1 = Unsafe.ReadUnaligned<T1>(data);
            T2 c2 = Unsafe.ReadUnaligned<T2>(data + sizeof(T1));
            T3 c3 = Unsafe.ReadUnaligned<T3>(data + sizeof(T1) + sizeof(T2));
            return world.CreateEntity(in c1, in c2, in c3);
        }
    }

    private static class QuadTrampoline<T1, T2, T3, T4>
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
        where T4 : unmanaged
    {
        public static readonly nint CreatePtr = (nint)(delegate*<World, byte*, Entity>)&Create;

        private static Entity Create(World world, byte* data)
        {
            T1 c1 = Unsafe.ReadUnaligned<T1>(data);
            T2 c2 = Unsafe.ReadUnaligned<T2>(data + sizeof(T1));
            T3 c3 = Unsafe.ReadUnaligned<T3>(data + sizeof(T1) + sizeof(T2));
            T4 c4 = Unsafe.ReadUnaligned<T4>(data + sizeof(T1) + sizeof(T2) + sizeof(T3));
            return world.CreateEntity(in c1, in c2, in c3, in c4);
        }
    }

    private byte* _buffer;
    private int _capacity;
    private int _writeOffset;
    private int _commandCount;
    private bool _disposed;

    public int CommandCount => _commandCount;
    public int BytesUsed => _writeOffset;
    public bool IsEmpty => _commandCount == 0;

    public EntityCommandBuffer(int initialCapacityBytes = 16384)
    {
        _capacity = Math.Max(1024, initialCapacityBytes);
        _buffer = (byte*)NativeMemory.AlignedAlloc((nuint)_capacity, 64);
    }

    public void DestroyEntity(Entity entity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var hdr = new CommandHeader { Kind = CommandKind.DestroyEntity, Entity = entity };
        WriteCommand(in hdr, ReadOnlySpan<byte>.Empty);
    }

    public void SetComponent<T>(Entity entity, in T value) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int size = sizeof(T);
        var hdr = new CommandHeader
        {
            Kind = CommandKind.SetComponent,
            PayloadBytes = size,
            Entity = entity,
            FnPtr1 = ComponentTrampoline<T>.SetPtr,
            Size1 = size
        };
        fixed (T* pVal = &value)
        {
            WriteCommand(in hdr, new ReadOnlySpan<byte>(pVal, size));
        }
    }

    public void RemoveComponent<T>(Entity entity) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var hdr = new CommandHeader
        {
            Kind = CommandKind.RemoveComponent,
            Entity = entity,
            FnPtr1 = ComponentTrampoline<T>.RemovePtr
        };
        WriteCommand(in hdr, ReadOnlySpan<byte>.Empty);
    }

    public void CreateEntity<T1>(in T1 c1) where T1 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int s1 = sizeof(T1);
        byte* ptr = Reserve(sizeof(CommandHeader) + s1);
        var hdr = new CommandHeader
        {
            Kind = CommandKind.CreateEntity1,
            PayloadBytes = s1,
            FnPtr1 = ComponentTrampoline<T1>.Create1Ptr,
            Size1 = s1
        };
        Unsafe.WriteUnaligned(ptr, hdr);
        Unsafe.WriteUnaligned(ptr + sizeof(CommandHeader), c1);
        _commandCount++;
    }

    public void CreateEntity<T1, T2>(in T1 c1, in T2 c2)
        where T1 : unmanaged
        where T2 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int s1 = sizeof(T1), s2 = sizeof(T2);
        int payload = s1 + s2;
        byte* ptr = Reserve(sizeof(CommandHeader) + payload);
        var hdr = new CommandHeader
        {
            Kind = CommandKind.CreateEntity2,
            PayloadBytes = payload,
            FnPtr1 = PairTrampoline<T1, T2>.CreatePtr
        };
        Unsafe.WriteUnaligned(ptr, hdr);
        byte* p = ptr + sizeof(CommandHeader);
        Unsafe.WriteUnaligned(p, c1);
        Unsafe.WriteUnaligned(p + s1, c2);
        _commandCount++;
    }

    public void CreateEntity<T1, T2, T3>(in T1 c1, in T2 c2, in T3 c3)
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int s1 = sizeof(T1), s2 = sizeof(T2), s3 = sizeof(T3);
        int payload = s1 + s2 + s3;
        byte* ptr = Reserve(sizeof(CommandHeader) + payload);
        var hdr = new CommandHeader
        {
            Kind = CommandKind.CreateEntity3,
            PayloadBytes = payload,
            FnPtr1 = TripleTrampoline<T1, T2, T3>.CreatePtr
        };
        Unsafe.WriteUnaligned(ptr, hdr);
        byte* p = ptr + sizeof(CommandHeader);
        Unsafe.WriteUnaligned(p, c1);
        Unsafe.WriteUnaligned(p + s1, c2);
        Unsafe.WriteUnaligned(p + s1 + s2, c3);
        _commandCount++;
    }

    public void CreateEntity<T1, T2, T3, T4>(in T1 c1, in T2 c2, in T3 c3, in T4 c4)
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
        where T4 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int s1 = sizeof(T1), s2 = sizeof(T2), s3 = sizeof(T3), s4 = sizeof(T4);
        int payload = s1 + s2 + s3 + s4;
        byte* ptr = Reserve(sizeof(CommandHeader) + payload);
        var hdr = new CommandHeader
        {
            Kind = CommandKind.CreateEntity4,
            PayloadBytes = payload,
            FnPtr1 = QuadTrampoline<T1, T2, T3, T4>.CreatePtr
        };
        Unsafe.WriteUnaligned(ptr, hdr);
        byte* p = ptr + sizeof(CommandHeader);
        Unsafe.WriteUnaligned(p, c1);
        Unsafe.WriteUnaligned(p + s1, c2);
        Unsafe.WriteUnaligned(p + s1 + s2, c3);
        Unsafe.WriteUnaligned(p + s1 + s2 + s3, c4);
        _commandCount++;
    }

    public void Playback(World world)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(world);

        int offset = 0;
        while (offset < _writeOffset)
        {
            CommandHeader hdr = Unsafe.ReadUnaligned<CommandHeader>(_buffer + offset);
            byte* payload = _buffer + offset + sizeof(CommandHeader);
            offset += sizeof(CommandHeader) + hdr.PayloadBytes;

            switch (hdr.Kind)
            {
                case CommandKind.DestroyEntity:
                    if (world.IsAlive(hdr.Entity))
                        world.DestroyEntity(hdr.Entity);
                    break;

                case CommandKind.SetComponent:
                    ((delegate*<World, Entity, byte*, void>)hdr.FnPtr1)(world, hdr.Entity, payload);
                    break;

                case CommandKind.RemoveComponent:
                    ((delegate*<World, Entity, void>)hdr.FnPtr1)(world, hdr.Entity);
                    break;

                case CommandKind.CreateEntity1:
                case CommandKind.CreateEntity2:
                case CommandKind.CreateEntity3:
                case CommandKind.CreateEntity4:
                    ((delegate*<World, byte*, Entity>)hdr.FnPtr1)(world, payload);
                    break;
            }
        }

        Clear();
    }

    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _writeOffset = 0;
        _commandCount = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteCommand(in CommandHeader hdr, ReadOnlySpan<byte> payload)
    {
        int total = checked(sizeof(CommandHeader) + payload.Length);
        byte* dst = Reserve(total);
        Unsafe.WriteUnaligned(dst, hdr);
        if (!payload.IsEmpty)
        {
            payload.CopyTo(new Span<byte>(dst + sizeof(CommandHeader), payload.Length));
        }
        _commandCount++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte* Reserve(int bytes)
    {
        if (bytes < 0)
            throw new ArgumentOutOfRangeException(nameof(bytes));
        long neededLong = (long)_writeOffset + bytes;
        if (neededLong > int.MaxValue)
            throw new InvalidOperationException("EntityCommandBuffer exceeded maximum addressable size.");
        int needed = (int)neededLong;
        if (needed > _capacity)
        {
            long doubled = (long)_capacity * 2L;
            int newCap = (int)Math.Min(int.MaxValue, Math.Max(doubled, neededLong));
            _buffer = (byte*)NativeMemory.AlignedRealloc(_buffer, (nuint)newCap, 64);
            _capacity = newCap;
        }
        byte* ptr = _buffer + _writeOffset;
        _writeOffset = needed;
        return ptr;
    }

    ~EntityCommandBuffer() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        if (_buffer != null)
        {
            NativeMemory.AlignedFree(_buffer);
            _buffer = null;
        }
    }
}
