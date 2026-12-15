namespace Glacier.Game.Tilemap;

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Game.Rendering;

/// <summary>
/// Unmanaged 2D tile grid chunk supporting O(1) tile queries, greedy rectangular collider merging,
/// and direct emission of 64-byte <see cref="SpriteInstanceData"/> render payloads.
/// </summary>
public unsafe sealed class TilemapChunk : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    public struct TileCell
    {
        public uint TileId; // 0 = empty
        public byte Solid;
        public byte FlipFlags; // bit 0 = flipX, bit 1 = flipY
        public ushort Metadata;
    }

    private TileCell* _cells;
    private bool _disposed;

    public int Width { get; }
    public int Height { get; }
    public float TileWidth { get; }
    public float TileHeight { get; }
    public float OriginX { get; }
    public float OriginY { get; }
    public int TileCount => Width * Height;

    public TilemapChunk(int width, int height, float tileWidth = 32f, float tileHeight = 32f, float originX = 0f, float originY = 0f)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (tileWidth <= 0f) throw new ArgumentOutOfRangeException(nameof(tileWidth));
        if (tileHeight <= 0f) throw new ArgumentOutOfRangeException(nameof(tileHeight));

        Width = width;
        Height = height;
        TileWidth = tileWidth;
        TileHeight = tileHeight;
        OriginX = originX;
        OriginY = originY;

        nuint bytes = checked((nuint)width * (nuint)height * (nuint)sizeof(TileCell));
        _cells = (TileCell*)NativeMemory.AlignedAlloc(bytes, 64);
        NativeMemory.Clear(_cells, bytes);
    }

    public void SetTile(int x, int y, uint tileId, bool solid = false, bool flipX = false, bool flipY = false, ushort metadata = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height)
            throw new ArgumentOutOfRangeException(x < 0 || x >= Width ? nameof(x) : nameof(y));

        ref TileCell cell = ref _cells[y * Width + x];
        cell.TileId = tileId;
        cell.Solid = solid ? (byte)1 : (byte)0;
        cell.FlipFlags = (byte)((flipX ? 1 : 0) | (flipY ? 2 : 0));
        cell.Metadata = metadata;
    }

    public TileCell GetTile(int x, int y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return default;
        return _cells[y * Width + x];
    }

    public bool IsSolid(int x, int y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return false;
        return _cells[y * Width + x].Solid != 0;
    }

    /// <summary>
    /// Runs 2D greedy meshing across solid tiles to emit the minimal set of axis-aligned collider boxes.
    /// </summary>
    public int ComputeMergedColliders(List<AABB2D> outBounds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(outBounds);

        int count = 0;
        bool[] visited = new bool[Width * Height];

        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int idx = y * Width + x;
                if (visited[idx] || _cells[idx].Solid == 0) continue;

                // Expand width along row y
                int runW = 1;
                while (x + runW < Width)
                {
                    int nextIdx = y * Width + (x + runW);
                    if (visited[nextIdx] || _cells[nextIdx].Solid == 0) break;
                    runW++;
                }

                // Expand height downward while full row span matches
                int runH = 1;
                while (y + runH < Height)
                {
                    bool rowMatches = true;
                    int rowBase = (y + runH) * Width;
                    for (int dx = 0; dx < runW; dx++)
                    {
                        int checkIdx = rowBase + x + dx;
                        if (visited[checkIdx] || _cells[checkIdx].Solid == 0)
                        {
                            rowMatches = false;
                            break;
                        }
                    }
                    if (!rowMatches) break;
                    runH++;
                }

                for (int dy = 0; dy < runH; dy++)
                {
                    int rowBase = (y + dy) * Width;
                    for (int dx = 0; dx < runW; dx++)
                        visited[rowBase + x + dx] = true;
                }

                float minX = OriginX + x * TileWidth;
                float minY = OriginY + y * TileHeight;
                float maxX = minX + runW * TileWidth;
                float maxY = minY + runH * TileHeight;
                outBounds.Add(new AABB2D(minX, minY, maxX, maxY));
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Spawns merged static collider entities into the ECS <see cref="World"/> and returns how many entities were created.
    /// </summary>
    public int BuildMergedColliders(World world, List<Entity>? outEntities = null, uint layerMask = 1, uint collidesWith = uint.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(world);
        var bounds = new List<AABB2D>();
        ComputeMergedColliders(bounds);

        for (int i = 0; i < bounds.Count; i++)
        {
            AABB2D box = bounds[i];
            float cx = 0.5f * (box.MinX + box.MaxX);
            float cy = 0.5f * (box.MinY + box.MaxY);
            float hw = 0.5f * box.Width;
            float hh = 0.5f * box.Height;

            Entity e = world.CreateEntity(
                new Position2D(cx, cy),
                AABB2D.FromCenterAndExtents(0f, 0f, hw, hh),
                RigidBody2D.Static(),
                new CollisionFilter(layerMask, collidesWith));

            outEntities?.Add(e);
        }

        return bounds.Count;
    }

    /// <summary>
    /// Emits GPU-ready <see cref="SpriteInstanceData"/> descriptors for all non-empty tiles in this chunk.
    /// Note: TileId 1 maps to atlas index 0, TileId 2 maps to atlas index 1, etc.
    /// </summary>
    public int EmitRenderInstances(
        int tilesetTextureId,
        int atlasColumns,
        int atlasRows,
        Span<SpriteInstanceData> outInstances,
        float layerDepth = 0f,
        Color32? tint = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (atlasColumns <= 0) throw new ArgumentOutOfRangeException(nameof(atlasColumns));
        if (atlasRows <= 0) throw new ArgumentOutOfRangeException(nameof(atlasRows));

        Color32 color = tint ?? Color32.White;
        float invCols = 1.0f / atlasColumns;
        float invRows = 1.0f / atlasRows;
        int written = 0;

        for (int y = 0; y < Height; y++)
        {
            float py = OriginY + y * TileHeight;
            int rowBase = y * Width;
            for (int x = 0; x < Width; x++)
            {
                TileCell cell = _cells[rowBase + x];
                if (cell.TileId == 0) continue;
                if (written >= outInstances.Length) return written;

                uint atlasIdx = cell.TileId - 1;
                int col = (int)(atlasIdx % (uint)atlasColumns);
                int row = (int)(atlasIdx / (uint)atlasColumns) % atlasRows;

                float u0 = col * invCols;
                float u1 = (col + 1) * invCols;
                float v0 = row * invRows;
                float v1 = (row + 1) * invRows;

                if ((cell.FlipFlags & 1) != 0) (u0, u1) = (u1, u0);
                if ((cell.FlipFlags & 2) != 0) (v0, v1) = (v1, v0);

                outInstances[written++] = new SpriteInstanceData(
                    OriginX + x * TileWidth,
                    py,
                    TileWidth,
                    TileHeight,
                    color,
                    (uint)Math.Max(0, tilesetTextureId),
                    u0, v0, u1, v1,
                    0f, 0f, 0f, layerDepth);
            }
        }

        return written;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NativeMemory.AlignedFree(_cells);
        _cells = null;
    }
}
