namespace Glacier.Game.Collision;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using Glacier.Game.Physics;

/// <summary>
/// Hardware-accelerated SIMD collision detection kernels for Glacier.Game.
/// Features 16-entity parallel AABB, AoS AABB, circle, and ray-slab evaluation via AVX-512, AVX2, and ARM64 AdvSimd.
/// </summary>
public static unsafe class CollisionKernels
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void CheckCollisionsAvx512(
        ReadOnlySpan<float> minX1, ReadOnlySpan<float> maxX1,
        ReadOnlySpan<float> minY1, ReadOnlySpan<float> maxY1,
        float targetMinX, float targetMaxX,
        float targetMinY, float targetMaxY,
        Span<ushort> collisionBitmask)
    {
        int count = minX1.Length;
        if (maxX1.Length < count) throw new ArgumentException("maxX1 must be at least as long as minX1.", nameof(maxX1));
        if (minY1.Length < count) throw new ArgumentException("minY1 must be at least as long as minX1.", nameof(minY1));
        if (maxY1.Length < count) throw new ArgumentException("maxY1 must be at least as long as minX1.", nameof(maxY1));
        int wordCount = (count + 15) / 16;
        if (collisionBitmask.Length < wordCount)
            throw new ArgumentException($"Collision bitmask span must have length at least {wordCount}", nameof(collisionBitmask));

        collisionBitmask[..wordCount].Clear();

        fixed (float* pMinX = minX1, pMaxX = maxX1)
        fixed (float* pMinY = minY1, pMaxY = maxY1)
        fixed (ushort* pOut = collisionBitmask)
        {
            int i = 0;
            int maskIdx = 0;

            if (Avx512F.IsSupported && count >= 16)
            {
                var vTgtMinX = Vector512.Create(targetMinX);
                var vTgtMaxX = Vector512.Create(targetMaxX);
                var vTgtMinY = Vector512.Create(targetMinY);
                var vTgtMaxY = Vector512.Create(targetMaxY);

                for (; i <= count - 16; i += 16)
                {
                    var c1 = Vector512.LessThanOrEqual(Vector512.Load(pMinX + i), vTgtMaxX);
                    var c2 = Vector512.GreaterThanOrEqual(Vector512.Load(pMaxX + i), vTgtMinX);
                    var c3 = Vector512.LessThanOrEqual(Vector512.Load(pMinY + i), vTgtMaxY);
                    var c4 = Vector512.GreaterThanOrEqual(Vector512.Load(pMaxY + i), vTgtMinY);

                    var hit = Vector512.BitwiseAnd(Vector512.BitwiseAnd(c1, c2), Vector512.BitwiseAnd(c3, c4));
                    pOut[maskIdx++] = (ushort)hit.ExtractMostSignificantBits();
                }
            }
            else if (Avx2.IsSupported && count >= 16)
            {
                var vTgtMinX = Vector256.Create(targetMinX);
                var vTgtMaxX = Vector256.Create(targetMaxX);
                var vTgtMinY = Vector256.Create(targetMinY);
                var vTgtMaxY = Vector256.Create(targetMaxY);

                for (; i <= count - 16; i += 16)
                {
                    var c1_0 = Vector256.LessThanOrEqual(Vector256.Load(pMinX + i), vTgtMaxX);
                    var c2_0 = Vector256.GreaterThanOrEqual(Vector256.Load(pMaxX + i), vTgtMinX);
                    var c3_0 = Vector256.LessThanOrEqual(Vector256.Load(pMinY + i), vTgtMaxY);
                    var c4_0 = Vector256.GreaterThanOrEqual(Vector256.Load(pMaxY + i), vTgtMinY);
                    var hit0 = Vector256.BitwiseAnd(Vector256.BitwiseAnd(c1_0, c2_0), Vector256.BitwiseAnd(c3_0, c4_0));
                    uint m0 = (uint)Vector256.ExtractMostSignificantBits(hit0);

                    var c1_1 = Vector256.LessThanOrEqual(Vector256.Load(pMinX + i + 8), vTgtMaxX);
                    var c2_1 = Vector256.GreaterThanOrEqual(Vector256.Load(pMaxX + i + 8), vTgtMinX);
                    var c3_1 = Vector256.LessThanOrEqual(Vector256.Load(pMinY + i + 8), vTgtMaxY);
                    var c4_1 = Vector256.GreaterThanOrEqual(Vector256.Load(pMaxY + i + 8), vTgtMinY);
                    var hit1 = Vector256.BitwiseAnd(Vector256.BitwiseAnd(c1_1, c2_1), Vector256.BitwiseAnd(c3_1, c4_1));
                    uint m1 = (uint)Vector256.ExtractMostSignificantBits(hit1);

                    pOut[maskIdx++] = (ushort)(m0 | (m1 << 8));
                }
            }
            else if (AdvSimd.IsSupported && count >= 16)
            {
                var vTgtMinX = Vector128.Create(targetMinX);
                var vTgtMaxX = Vector128.Create(targetMaxX);
                var vTgtMinY = Vector128.Create(targetMinY);
                var vTgtMaxY = Vector128.Create(targetMaxY);

                for (; i <= count - 16; i += 16)
                {
                    uint combinedMask = 0;
                    for (int c = 0; c < 4; c++)
                    {
                        int offset = i + (c * 4);
                        var c1 = Vector128.LessThanOrEqual(Vector128.Load(pMinX + offset), vTgtMaxX);
                        var c2 = Vector128.GreaterThanOrEqual(Vector128.Load(pMaxX + offset), vTgtMinX);
                        var c3 = Vector128.LessThanOrEqual(Vector128.Load(pMinY + offset), vTgtMaxY);
                        var c4 = Vector128.GreaterThanOrEqual(Vector128.Load(pMaxY + offset), vTgtMinY);
                        var hit = Vector128.BitwiseAnd(Vector128.BitwiseAnd(c1, c2), Vector128.BitwiseAnd(c3, c4));
                        uint bits = (uint)Vector128.ExtractMostSignificantBits(hit);
                        combinedMask |= (bits << (c * 4));
                    }
                    pOut[maskIdx++] = (ushort)combinedMask;
                }
            }

            ushort tailMask = 0;
            int tailBit = 0;
            for (; i < count; i++)
            {
                bool hit = (pMinX[i] <= targetMaxX && pMaxX[i] >= targetMinX) &&
                           (pMinY[i] <= targetMaxY && pMaxY[i] >= targetMinY);
                if (hit) tailMask |= (ushort)(1 << tailBit);
                tailBit++;

                if (tailBit == 16)
                {
                    if (maskIdx < collisionBitmask.Length) pOut[maskIdx++] = tailMask;
                    tailMask = 0;
                    tailBit = 0;
                }
            }
            if (tailBit > 0 && maskIdx < collisionBitmask.Length) pOut[maskIdx++] = tailMask;
        }
    }

    /// <summary>
    /// Vectorized AoS AABB2D collision check testing 4 boxes per 512-bit SIMD register (or 2 per 256-bit register).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void CheckCollisions(
        ReadOnlySpan<AABB2D> boxes,
        in AABB2D target,
        Span<ushort> collisionBitmask)
    {
        int count = boxes.Length;
        int wordCount = (count + 15) / 16;
        if (collisionBitmask.Length < wordCount)
            throw new ArgumentException($"Collision bitmask span must have length at least {wordCount}", nameof(collisionBitmask));

        collisionBitmask[..wordCount].Clear();
        if (count == 0) return;

        fixed (AABB2D* pBoxes = boxes)
        fixed (ushort* pOut = collisionBitmask)
        {
            float* pF = (float*)pBoxes;
            int i = 0;
            int outIdx = 0;

            if (Avx512F.IsSupported && count >= 16)
            {
                // AABB2D layout per box: [MinX, MinY, MaxX, MaxY]
                // Overlap iff: (MinX <= tMaxX) & (MinY <= tMaxY) & (MaxX >= tMinX) & (MaxY >= tMinY)
                // Negate MaxX,MaxY comparison via: [-MinX, -MinY, MaxX, MaxY] >= [-tMaxX, -tMaxY, tMinX, tMinY]
                // Or simpler: compare 4 boxes at once against [tMaxX, tMaxY, tMinX, tMinY] and mask lanes!
                var vRef = Vector512.Create(
                    target.MaxX, target.MaxY, target.MinX, target.MinY,
                    target.MaxX, target.MaxY, target.MinX, target.MinY,
                    target.MaxX, target.MaxY, target.MinX, target.MinY,
                    target.MaxX, target.MaxY, target.MinX, target.MinY);
                var vSignFlip = Vector512.Create(
                    -1f, -1f, 1f, 1f,
                    -1f, -1f, 1f, 1f,
                    -1f, -1f, 1f, 1f,
                    -1f, -1f, 1f, 1f);
                var vRefSigned = Vector512.Multiply(vRef, vSignFlip);

                for (; i <= count - 16; i += 16)
                {
                    uint word = 0;
                    for (int g = 0; g < 4; g++)
                    {
                        var vBox = Vector512.Multiply(Vector512.Load(pF + ((i + g * 4) * 4)), vSignFlip);
                        uint laneBits = (uint)Vector512.GreaterThanOrEqual(vBox, vRefSigned).ExtractMostSignificantBits();
                        // Box k in group g hits iff all 4 bits (0xF << (k*4)) are 1
                        for (int k = 0; k < 4; k++)
                        {
                            if (((laneBits >> (k * 4)) & 0xFu) == 0xFu)
                            {
                                word |= 1u << (g * 4 + k);
                            }
                        }
                    }
                    pOut[outIdx++] = (ushort)word;
                }
            }
            else if (Avx2.IsSupported && count >= 16)
            {
                var vRef = Vector256.Create(target.MaxX, target.MaxY, target.MinX, target.MinY, target.MaxX, target.MaxY, target.MinX, target.MinY);
                var vSignFlip = Vector256.Create(-1f, -1f, 1f, 1f, -1f, -1f, 1f, 1f);
                var vRefSigned = Vector256.Multiply(vRef, vSignFlip);

                for (; i <= count - 16; i += 16)
                {
                    uint word = 0;
                    for (int g = 0; g < 8; g++)
                    {
                        var vBox = Vector256.Multiply(Vector256.Load(pF + ((i + g * 2) * 4)), vSignFlip);
                        uint laneBits = (uint)Vector256.GreaterThanOrEqual(vBox, vRefSigned).ExtractMostSignificantBits();
                        if ((laneBits & 0x0Fu) == 0x0Fu) word |= 1u << (g * 2);
                        if ((laneBits & 0xF0u) == 0xF0u) word |= 1u << (g * 2 + 1);
                    }
                    pOut[outIdx++] = (ushort)word;
                }
            }
            else if (AdvSimd.IsSupported && count >= 16)
            {
                var vRef = Vector128.Create(target.MaxX, target.MaxY, target.MinX, target.MinY);
                var vSignFlip = Vector128.Create(-1f, -1f, 1f, 1f);
                var vRefSigned = Vector128.Multiply(vRef, vSignFlip);

                for (; i <= count - 16; i += 16)
                {
                    uint word = 0;
                    for (int g = 0; g < 16; g++)
                    {
                        var vBox = Vector128.Multiply(Vector128.Load(pF + ((i + g) * 4)), vSignFlip);
                        uint laneBits = (uint)Vector128.GreaterThanOrEqual(vBox, vRefSigned).ExtractMostSignificantBits();
                        if ((laneBits & 0x0Fu) == 0x0Fu) word |= 1u << g;
                    }
                    pOut[outIdx++] = (ushort)word;
                }
            }

            ushort tailWord = 0;
            int bit = 0;
            for (; i < count; i++)
            {
                ref readonly AABB2D b = ref pBoxes[i];
                bool hit = (b.MinX <= target.MaxX && b.MaxX >= target.MinX) &&
                           (b.MinY <= target.MaxY && b.MaxY >= target.MinY);
                if (hit) tailWord |= (ushort)(1 << bit);
                bit++;

                if (bit == 16)
                {
                    if (outIdx < collisionBitmask.Length) pOut[outIdx++] = tailWord;
                    tailWord = 0;
                    bit = 0;
                }
            }

            if (bit > 0 && outIdx < collisionBitmask.Length)
            {
                pOut[outIdx++] = tailWord;
            }
        }
    }

    public static void ScalarCheckCollisions(
        ReadOnlySpan<float> minX1, ReadOnlySpan<float> maxX1,
        ReadOnlySpan<float> minY1, ReadOnlySpan<float> maxY1,
        float targetMinX, float targetMaxX,
        float targetMinY, float targetMaxY,
        Span<ushort> collisionBitmask)
    {
        int count = minX1.Length;
        if (maxX1.Length < count) throw new ArgumentException("maxX1 must be at least as long as minX1.", nameof(maxX1));
        if (minY1.Length < count) throw new ArgumentException("minY1 must be at least as long as minX1.", nameof(minY1));
        if (maxY1.Length < count) throw new ArgumentException("maxY1 must be at least as long as minX1.", nameof(maxY1));
        int wordCount = (count + 15) / 16;
        if (collisionBitmask.Length < wordCount)
            throw new ArgumentException($"Collision bitmask span must have length at least {wordCount}", nameof(collisionBitmask));
        collisionBitmask[..wordCount].Clear();

        ushort word = 0;
        int bit = 0;
        int outIdx = 0;

        for (int i = 0; i < count; i++)
        {
            bool hit = (minX1[i] <= targetMaxX && maxX1[i] >= targetMinX) &&
                       (minY1[i] <= targetMaxY && maxY1[i] >= targetMinY);
            if (hit) word |= (ushort)(1 << bit);
            bit++;

            if (bit == 16)
            {
                collisionBitmask[outIdx++] = word;
                word = 0;
                bit = 0;
            }
        }

        if (bit > 0 && outIdx < collisionBitmask.Length)
        {
            collisionBitmask[outIdx++] = word;
        }
    }

    /// <summary>
    /// Vectorized circle-to-circle collision test evaluating distance squared vs (r1 + r2)^2
    /// across AVX-512, AVX2, and ARM64 AdvSimd.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void CheckCircleCollisions(
        ReadOnlySpan<float> posX, ReadOnlySpan<float> posY, ReadOnlySpan<float> radii,
        float targetX, float targetY, float targetRadius,
        Span<ushort> collisionBitmask)
    {
        int count = posX.Length;
        if (posY.Length < count) throw new ArgumentException("posY must be at least as long as posX.", nameof(posY));
        if (radii.Length < count) throw new ArgumentException("radii must be at least as long as posX.", nameof(radii));
        int wordCount = (count + 15) / 16;
        if (collisionBitmask.Length < wordCount)
            throw new ArgumentException($"Collision bitmask span must have length at least {wordCount}", nameof(collisionBitmask));
        collisionBitmask[..wordCount].Clear();

        fixed (float* pX = posX, pY = posY, pR = radii)
        fixed (ushort* pOut = collisionBitmask)
        {
            int i = 0;
            int maskIdx = 0;

            if (Avx512F.IsSupported && count >= 16)
            {
                var vTgtX = Vector512.Create(targetX);
                var vTgtY = Vector512.Create(targetY);
                var vTgtR = Vector512.Create(targetRadius);

                for (; i <= count - 16; i += 16)
                {
                    var dx = Vector512.Subtract(Vector512.Load(pX + i), vTgtX);
                    var dy = Vector512.Subtract(Vector512.Load(pY + i), vTgtY);
                    var distSq = Avx512F.FusedMultiplyAdd(dx, dx, Vector512.Multiply(dy, dy));
                    var rSum = Vector512.Add(Vector512.Load(pR + i), vTgtR);
                    var hit = Vector512.LessThanOrEqual(distSq, Vector512.Multiply(rSum, rSum));
                    pOut[maskIdx++] = (ushort)hit.ExtractMostSignificantBits();
                }
            }
            else if (Avx2.IsSupported && count >= 16)
            {
                var vTgtX = Vector256.Create(targetX);
                var vTgtY = Vector256.Create(targetY);
                var vTgtR = Vector256.Create(targetRadius);

                for (; i <= count - 16; i += 16)
                {
                    var dx0 = Vector256.Subtract(Vector256.Load(pX + i), vTgtX);
                    var dy0 = Vector256.Subtract(Vector256.Load(pY + i), vTgtY);
                    var distSq0 = Vector256.Add(Vector256.Multiply(dx0, dx0), Vector256.Multiply(dy0, dy0));
                    var rSum0 = Vector256.Add(Vector256.Load(pR + i), vTgtR);
                    var hit0 = Vector256.LessThanOrEqual(distSq0, Vector256.Multiply(rSum0, rSum0));
                    uint m0 = (uint)Vector256.ExtractMostSignificantBits(hit0);

                    var dx1 = Vector256.Subtract(Vector256.Load(pX + i + 8), vTgtX);
                    var dy1 = Vector256.Subtract(Vector256.Load(pY + i + 8), vTgtY);
                    var distSq1 = Vector256.Add(Vector256.Multiply(dx1, dx1), Vector256.Multiply(dy1, dy1));
                    var rSum1 = Vector256.Add(Vector256.Load(pR + i + 8), vTgtR);
                    var hit1 = Vector256.LessThanOrEqual(distSq1, Vector256.Multiply(rSum1, rSum1));
                    uint m1 = (uint)Vector256.ExtractMostSignificantBits(hit1);

                    pOut[maskIdx++] = (ushort)(m0 | (m1 << 8));
                }
            }
            else if (AdvSimd.IsSupported && count >= 16)
            {
                var vTgtX = Vector128.Create(targetX);
                var vTgtY = Vector128.Create(targetY);
                var vTgtR = Vector128.Create(targetRadius);

                for (; i <= count - 16; i += 16)
                {
                    uint combined = 0;
                    for (int c = 0; c < 4; c++)
                    {
                        int off = i + c * 4;
                        var dx = Vector128.Subtract(Vector128.Load(pX + off), vTgtX);
                        var dy = Vector128.Subtract(Vector128.Load(pY + off), vTgtY);
                        var distSq = Vector128.Add(Vector128.Multiply(dx, dx), Vector128.Multiply(dy, dy));
                        var rSum = Vector128.Add(Vector128.Load(pR + off), vTgtR);
                        var hit = Vector128.LessThanOrEqual(distSq, Vector128.Multiply(rSum, rSum));
                        combined |= ((uint)Vector128.ExtractMostSignificantBits(hit) << (c * 4));
                    }
                    pOut[maskIdx++] = (ushort)combined;
                }
            }

            ushort tailWord = 0;
            int bit = 0;
            for (; i < count; i++)
            {
                float dx = pX[i] - targetX;
                float dy = pY[i] - targetY;
                float distSq = (dx * dx) + (dy * dy);
                float rSum = pR[i] + targetRadius;
                if (distSq <= (rSum * rSum)) tailWord |= (ushort)(1 << bit);
                bit++;

                if (bit == 16)
                {
                    if (maskIdx < collisionBitmask.Length) pOut[maskIdx++] = tailWord;
                    tailWord = 0;
                    bit = 0;
                }
            }

            if (bit > 0 && maskIdx < collisionBitmask.Length)
            {
                pOut[maskIdx++] = tailWord;
            }
        }
    }

    /// <summary>
    /// 16-wide AVX-512 / AVX2 slab ray-vs-AABB intersection returning hit bitmask and entry distances.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void IntersectRayAabbBatchAvx512(
        ReadOnlySpan<float> minX, ReadOnlySpan<float> maxX,
        ReadOnlySpan<float> minY, ReadOnlySpan<float> maxY,
        float originX, float originY,
        float invDirX, float invDirY,
        float maxDistance,
        Span<float> tHitOut,
        Span<ushort> hitBitmask)
    {
        int count = minX.Length;
        if (maxX.Length < count) throw new ArgumentException("maxX must be at least as long as minX.", nameof(maxX));
        if (minY.Length < count) throw new ArgumentException("minY must be at least as long as minX.", nameof(minY));
        if (maxY.Length < count) throw new ArgumentException("maxY must be at least as long as minX.", nameof(maxY));
        if (tHitOut.Length < count) throw new ArgumentException("tHitOut must be at least as long as minX.", nameof(tHitOut));
        int wordCount = (count + 15) / 16;
        if (hitBitmask.Length < wordCount)
            throw new ArgumentException($"Hit bitmask span must have length at least {wordCount}", nameof(hitBitmask));
        hitBitmask[..wordCount].Clear();
        if (count == 0) return;

        fixed (float* pMinX = minX, pMaxX = maxX, pMinY = minY, pMaxY = maxY, pT = tHitOut)
        fixed (ushort* pOut = hitBitmask)
        {
            int i = 0;
            int maskIdx = 0;

            if (Avx512F.IsSupported && count >= 16)
            {
                var vOx = Vector512.Create(originX);
                var vOy = Vector512.Create(originY);
                var vInvDx = Vector512.Create(invDirX);
                var vInvDy = Vector512.Create(invDirY);
                var vZero = Vector512<float>.Zero;
                var vMaxD = Vector512.Create(maxDistance);

                for (; i <= count - 16; i += 16)
                {
                    var tx1 = Vector512.Multiply(Vector512.Subtract(Vector512.Load(pMinX + i), vOx), vInvDx);
                    var tx2 = Vector512.Multiply(Vector512.Subtract(Vector512.Load(pMaxX + i), vOx), vInvDx);
                    var ty1 = Vector512.Multiply(Vector512.Subtract(Vector512.Load(pMinY + i), vOy), vInvDy);
                    var ty2 = Vector512.Multiply(Vector512.Subtract(Vector512.Load(pMaxY + i), vOy), vInvDy);

                    var tmin = Vector512.Max(Vector512.Min(tx1, tx2), Vector512.Min(ty1, ty2));
                    var tmax = Vector512.Min(Vector512.Max(tx1, tx2), Vector512.Max(ty1, ty2));

                    var tEntry = Vector512.Max(tmin, vZero);
                    Vector512.Store(tEntry, pT + i);

                    var hit = Vector512.BitwiseAnd(
                        Vector512.LessThanOrEqual(tmin, tmax),
                        Vector512.BitwiseAnd(
                            Vector512.GreaterThanOrEqual(tmax, vZero),
                            Vector512.LessThanOrEqual(tEntry, vMaxD)));
                    pOut[maskIdx++] = (ushort)hit.ExtractMostSignificantBits();
                }
            }
            else if (Avx2.IsSupported && count >= 16)
            {
                var vOx = Vector256.Create(originX);
                var vOy = Vector256.Create(originY);
                var vInvDx = Vector256.Create(invDirX);
                var vInvDy = Vector256.Create(invDirY);
                var vZero = Vector256<float>.Zero;
                var vMaxD = Vector256.Create(maxDistance);

                for (; i <= count - 16; i += 16)
                {
                    var tx1_0 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMinX + i), vOx), vInvDx);
                    var tx2_0 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMaxX + i), vOx), vInvDx);
                    var ty1_0 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMinY + i), vOy), vInvDy);
                    var ty2_0 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMaxY + i), vOy), vInvDy);
                    var tmin0 = Vector256.Max(Vector256.Min(tx1_0, tx2_0), Vector256.Min(ty1_0, ty2_0));
                    var tmax0 = Vector256.Min(Vector256.Max(tx1_0, tx2_0), Vector256.Max(ty1_0, ty2_0));
                    var tEntry0 = Vector256.Max(tmin0, vZero);
                    Vector256.Store(tEntry0, pT + i);
                    var hit0 = Vector256.BitwiseAnd(Vector256.LessThanOrEqual(tmin0, tmax0), Vector256.BitwiseAnd(Vector256.GreaterThanOrEqual(tmax0, vZero), Vector256.LessThanOrEqual(tEntry0, vMaxD)));
                    uint m0 = (uint)Vector256.ExtractMostSignificantBits(hit0);

                    var tx1_1 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMinX + i + 8), vOx), vInvDx);
                    var tx2_1 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMaxX + i + 8), vOx), vInvDx);
                    var ty1_1 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMinY + i + 8), vOy), vInvDy);
                    var ty2_1 = Vector256.Multiply(Vector256.Subtract(Vector256.Load(pMaxY + i + 8), vOy), vInvDy);
                    var tmin1 = Vector256.Max(Vector256.Min(tx1_1, tx2_1), Vector256.Min(ty1_1, ty2_1));
                    var tmax1 = Vector256.Min(Vector256.Max(tx1_1, tx2_1), Vector256.Max(ty1_1, ty2_1));
                    var tEntry1 = Vector256.Max(tmin1, vZero);
                    Vector256.Store(tEntry1, pT + i + 8);
                    var hit1 = Vector256.BitwiseAnd(Vector256.LessThanOrEqual(tmin1, tmax1), Vector256.BitwiseAnd(Vector256.GreaterThanOrEqual(tmax1, vZero), Vector256.LessThanOrEqual(tEntry1, vMaxD)));
                    uint m1 = (uint)Vector256.ExtractMostSignificantBits(hit1);

                    pOut[maskIdx++] = (ushort)(m0 | (m1 << 8));
                }
            }
            else if (AdvSimd.IsSupported && count >= 16)
            {
                var vOx = Vector128.Create(originX);
                var vOy = Vector128.Create(originY);
                var vInvDx = Vector128.Create(invDirX);
                var vInvDy = Vector128.Create(invDirY);
                var vZero = Vector128<float>.Zero;
                var vMaxD = Vector128.Create(maxDistance);

                for (; i <= count - 16; i += 16)
                {
                    uint combined = 0;
                    for (int c = 0; c < 4; c++)
                    {
                        int off = i + c * 4;
                        var tx1 = Vector128.Multiply(Vector128.Subtract(Vector128.Load(pMinX + off), vOx), vInvDx);
                        var tx2 = Vector128.Multiply(Vector128.Subtract(Vector128.Load(pMaxX + off), vOx), vInvDx);
                        var ty1 = Vector128.Multiply(Vector128.Subtract(Vector128.Load(pMinY + off), vOy), vInvDy);
                        var ty2 = Vector128.Multiply(Vector128.Subtract(Vector128.Load(pMaxY + off), vOy), vInvDy);
                        var tmin = Vector128.Max(Vector128.Min(tx1, tx2), Vector128.Min(ty1, ty2));
                        var tmax = Vector128.Min(Vector128.Max(tx1, tx2), Vector128.Max(ty1, ty2));
                        var tEntry = Vector128.Max(tmin, vZero);
                        Vector128.Store(tEntry, pT + off);
                        var hit = Vector128.BitwiseAnd(Vector128.LessThanOrEqual(tmin, tmax), Vector128.BitwiseAnd(Vector128.GreaterThanOrEqual(tmax, vZero), Vector128.LessThanOrEqual(tEntry, vMaxD)));
                        combined |= (uint)Vector128.ExtractMostSignificantBits(hit) << (c * 4);
                    }
                    pOut[maskIdx++] = (ushort)combined;
                }
            }

            ushort tail = 0;
            int bit = 0;
            for (; i < count; i++)
            {
                float tx1 = (pMinX[i] - originX) * invDirX;
                float tx2 = (pMaxX[i] - originX) * invDirX;
                float ty1 = (pMinY[i] - originY) * invDirY;
                float ty2 = (pMaxY[i] - originY) * invDirY;
                float tmin = MathF.Max(MathF.Min(tx1, tx2), MathF.Min(ty1, ty2));
                float tmax = MathF.Min(MathF.Max(tx1, tx2), MathF.Max(ty1, ty2));
                float entry = MathF.Max(tmin, 0f);
                pT[i] = entry;
                if (tmin <= tmax && tmax >= 0f && entry <= maxDistance)
                {
                    tail |= (ushort)(1 << bit);
                }
                bit++;
                if (bit == 16)
                {
                    if (maskIdx < hitBitmask.Length) pOut[maskIdx++] = tail;
                    tail = 0;
                    bit = 0;
                }
            }
            if (bit > 0 && maskIdx < hitBitmask.Length) pOut[maskIdx++] = tail;
        }
    }
}
