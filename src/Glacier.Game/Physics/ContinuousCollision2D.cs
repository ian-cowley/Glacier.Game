namespace Glacier.Game.Physics;

using System;
using System.Numerics;

/// <summary>
/// Swept Time-Of-Impact (TOI) Continuous Collision Detection helpers preventing high-speed tunneling.
/// </summary>
public static class ContinuousCollision2D
{
    /// <summary>
    /// Computes exact swept Time-Of-Impact in [0, 1] between two moving circles.
    /// </summary>
    public static bool SweepCircles(
        Vector2 centerA, float radiusA, Vector2 deltaA,
        Vector2 centerB, float radiusB, Vector2 deltaB,
        out float toi, out Vector2 normal)
    {
        Vector2 relPos = centerA - centerB;
        Vector2 relVel = deltaA - deltaB;
        float sumR = radiusA + radiusB;
        float c = Vector2.Dot(relPos, relPos) - sumR * sumR;

        if (c <= 0f)
        {
            toi = 0f;
            float len = relPos.Length();
            normal = len > 1e-6f ? relPos / len : new Vector2(1f, 0f);
            return true;
        }

        float a = Vector2.Dot(relVel, relVel);
        if (a < 1e-10f)
        {
            toi = 1f;
            normal = Vector2.Zero;
            return false;
        }

        float b = Vector2.Dot(relPos, relVel);
        if (b >= 0f)
        {
            toi = 1f;
            normal = Vector2.Zero;
            return false;
        }

        float disc = b * b - a * c;
        if (disc < 0f)
        {
            toi = 1f;
            normal = Vector2.Zero;
            return false;
        }

        float t = (-b - MathF.Sqrt(disc)) / a;
        if (t < 0f || t > 1f)
        {
            toi = 1f;
            normal = Vector2.Zero;
            return false;
        }

        toi = t;
        Vector2 hitRel = relPos + relVel * t;
        float hitLen = hitRel.Length();
        normal = hitLen > 1e-6f ? hitRel / hitLen : new Vector2(1f, 0f);
        return true;
    }

    /// <summary>
    /// Computes exact swept Time-Of-Impact in [0, 1] between a moving AABB and a stationary (or relative-velocity) AABB.
    /// </summary>
    public static bool SweepAabbs(
        in AABB2D boxA, Vector2 deltaA,
        in AABB2D boxB, Vector2 deltaB,
        out float toi, out Vector2 normal)
    {
        if (boxA.Overlaps(boxB))
        {
            toi = 0f;
            float cxA = (boxA.MinX + boxA.MaxX) * 0.5f;
            float cyA = (boxA.MinY + boxA.MaxY) * 0.5f;
            float cxB = (boxB.MinX + boxB.MaxX) * 0.5f;
            float cyB = (boxB.MinY + boxB.MaxY) * 0.5f;
            float ox = MathF.Min(boxA.MaxX, boxB.MaxX) - MathF.Max(boxA.MinX, boxB.MinX);
            float oy = MathF.Min(boxA.MaxY, boxB.MaxY) - MathF.Max(boxA.MinY, boxB.MinY);
            normal = ox < oy
                ? new Vector2(cxA < cxB ? -1f : 1f, 0f)
                : new Vector2(0f, cyA < cyB ? -1f : 1f);
            return true;
        }

        Vector2 rv = deltaA - deltaB;
        float tEnterX, tExitX;
        if (MathF.Abs(rv.X) < 1e-8f)
        {
            if (boxA.MaxX < boxB.MinX || boxA.MinX > boxB.MaxX)
            {
                toi = 1f;
                normal = Vector2.Zero;
                return false;
            }
            tEnterX = float.NegativeInfinity;
            tExitX = float.PositiveInfinity;
        }
        else if (rv.X > 0f)
        {
            tEnterX = (boxB.MinX - boxA.MaxX) / rv.X;
            tExitX = (boxB.MaxX - boxA.MinX) / rv.X;
        }
        else
        {
            tEnterX = (boxB.MaxX - boxA.MinX) / rv.X;
            tExitX = (boxB.MinX - boxA.MaxX) / rv.X;
        }

        float tEnterY, tExitY;
        if (MathF.Abs(rv.Y) < 1e-8f)
        {
            if (boxA.MaxY < boxB.MinY || boxA.MinY > boxB.MaxY)
            {
                toi = 1f;
                normal = Vector2.Zero;
                return false;
            }
            tEnterY = float.NegativeInfinity;
            tExitY = float.PositiveInfinity;
        }
        else if (rv.Y > 0f)
        {
            tEnterY = (boxB.MinY - boxA.MaxY) / rv.Y;
            tExitY = (boxB.MaxY - boxA.MinY) / rv.Y;
        }
        else
        {
            tEnterY = (boxB.MaxY - boxA.MinY) / rv.Y;
            tExitY = (boxB.MinY - boxA.MaxY) / rv.Y;
        }

        float entry = MathF.Max(tEnterX, tEnterY);
        float exit = MathF.Min(tExitX, tExitY);

        if (entry > exit || exit < 0f || entry < 0f || entry > 1f)
        {
            toi = 1f;
            normal = Vector2.Zero;
            return false;
        }

        toi = entry;
        if (tEnterX > tEnterY)
            normal = new Vector2(rv.X > 0f ? -1f : 1f, 0f);
        else
            normal = new Vector2(0f, rv.Y > 0f ? -1f : 1f);
        return true;
    }
}
