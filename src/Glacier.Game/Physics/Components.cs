namespace Glacier.Game.Physics;

using System;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Position2D : IEquatable<Position2D>
{
    public float X;
    public float Y;

    public Position2D(float x, float y)
    {
        X = x;
        Y = y;
    }

    public bool Equals(Position2D other) => X.Equals(other.X) && Y.Equals(other.Y);
    public override string ToString() => $"Position2D({X}, {Y})";
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Velocity2D : IEquatable<Velocity2D>
{
    public float X;
    public float Y;

    public Velocity2D(float x, float y)
    {
        X = x;
        Y = y;
    }

    public bool Equals(Velocity2D other) => X.Equals(other.X) && Y.Equals(other.Y);
    public override string ToString() => $"Velocity2D({X}, {Y})";
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Acceleration2D : IEquatable<Acceleration2D>
{
    public float X;
    public float Y;

    public Acceleration2D(float x, float y)
    {
        X = x;
        Y = y;
    }

    public bool Equals(Acceleration2D other) => X.Equals(other.X) && Y.Equals(other.Y);
    public override string ToString() => $"Acceleration2D({X}, {Y})";
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Rotation2D : IEquatable<Rotation2D>
{
    public float AngleRadians;

    public Rotation2D(float angleRadians) => AngleRadians = angleRadians;
    public bool Equals(Rotation2D other) => AngleRadians.Equals(other.AngleRadians);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct AngularVelocity2D : IEquatable<AngularVelocity2D>
{
    public float RadiansPerSecond;

    public AngularVelocity2D(float radiansPerSecond) => RadiansPerSecond = radiansPerSecond;
    public bool Equals(AngularVelocity2D other) => RadiansPerSecond.Equals(other.RadiansPerSecond);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct AABB2D : IEquatable<AABB2D>
{
    public float MinX;
    public float MinY;
    public float MaxX;
    public float MaxY;

    public AABB2D(float minX, float minY, float maxX, float maxY)
    {
        MinX = minX;
        MinY = minY;
        MaxX = maxX;
        MaxY = maxY;
    }

    public static AABB2D FromCenterAndExtents(float cx, float cy, float halfW, float halfH)
    {
        return new AABB2D(cx - halfW, cy - halfH, cx + halfW, cy + halfH);
    }

    public float Width => MaxX - MinX;
    public float Height => MaxY - MinY;

    public bool Overlaps(in AABB2D other)
    {
        return MinX <= other.MaxX && MaxX >= other.MinX &&
               MinY <= other.MaxY && MaxY >= other.MinY;
    }

    public AABB2D Translated(float dx, float dy) =>
        new(MinX + dx, MinY + dy, MaxX + dx, MaxY + dy);

    public static AABB2D Union(in AABB2D a, in AABB2D b) =>
        new(MathF.Min(a.MinX, b.MinX), MathF.Min(a.MinY, b.MinY),
            MathF.Max(a.MaxX, b.MaxX), MathF.Max(a.MaxY, b.MaxY));

    public float HalfPerimeter => (MaxX - MinX) + (MaxY - MinY);

    public bool Contains(in AABB2D other) =>
        MinX <= other.MinX && MaxX >= other.MaxX &&
        MinY <= other.MinY && MaxY >= other.MaxY;

    public bool Equals(AABB2D other) =>
        MinX.Equals(other.MinX) && MinY.Equals(other.MinY) &&
        MaxX.Equals(other.MaxX) && MaxY.Equals(other.MaxY);

    public override string ToString() => $"AABB2D([{MinX}, {MinY}] to [{MaxX}, {MaxY}])";
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CircleCollider2D : IEquatable<CircleCollider2D>
{
    public float Radius;

    public CircleCollider2D(float radius)
    {
        Radius = radius;
    }

    public bool Equals(CircleCollider2D other) => Radius.Equals(other.Radius);
    public override string ToString() => $"CircleCollider2D(Radius: {Radius})";
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RigidBody2D : IEquatable<RigidBody2D>
{
    public float Mass;
    public float InvMass;
    public float Restitution;
    public float Drag;
    public byte IsStatic; // 0 = dynamic, 1 = static

    public RigidBody2D(float mass, float restitution = 0.8f, float drag = 0.01f, bool isStatic = false)
    {
        Mass = mass;
        InvMass = (isStatic || mass <= 0f) ? 0f : 1f / mass;
        Restitution = restitution;
        Drag = drag;
        IsStatic = (byte)(isStatic ? 1 : 0);
    }

    public static RigidBody2D Dynamic(float mass = 1.0f, float restitution = 0.5f, float drag = 0.01f) =>
        new(mass, restitution, drag, isStatic: false);

    public static RigidBody2D Static(float restitution = 0.5f) =>
        new(0f, restitution, 0f, isStatic: true);

    public bool Equals(RigidBody2D other) =>
        Mass.Equals(other.Mass) &&
        InvMass.Equals(other.InvMass) &&
        Restitution.Equals(other.Restitution) &&
        Drag.Equals(other.Drag) &&
        IsStatic == other.IsStatic;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct PhysicsMaterial2D : IEquatable<PhysicsMaterial2D>
{
    public float Friction;
    public float Restitution;
    public float Compliance;

    public PhysicsMaterial2D(float friction = 0.4f, float restitution = 0.3f, float compliance = 0f)
    {
        Friction = friction;
        Restitution = restitution;
        Compliance = compliance;
    }

    public bool Equals(PhysicsMaterial2D other) =>
        Friction.Equals(other.Friction) && Restitution.Equals(other.Restitution) && Compliance.Equals(other.Compliance);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CollisionFilter : IEquatable<CollisionFilter>
{
    public uint Layer;
    public uint Mask;

    public static readonly CollisionFilter Default = new(1u, uint.MaxValue);

    public CollisionFilter(uint layer, uint mask)
    {
        Layer = layer;
        Mask = mask;
    }

    public bool CanCollideWith(in CollisionFilter other) =>
        (Layer & other.Mask) != 0 && (other.Layer & Mask) != 0;

    public bool Equals(CollisionFilter other) => Layer == other.Layer && Mask == other.Mask;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CcdBody2D : IEquatable<CcdBody2D>
{
    public byte Enabled;
    public float MotionThreshold;

    public CcdBody2D(bool enabled = true, float motionThreshold = 0.25f)
    {
        Enabled = (byte)(enabled ? 1 : 0);
        MotionThreshold = motionThreshold;
    }

    public bool Equals(CcdBody2D other) => Enabled == other.Enabled && MotionThreshold.Equals(other.MotionThreshold);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ContactManifold2D
{
    public int EntityIdA;
    public int EntityIdB;
    public float NormalX;
    public float NormalY;
    public float Penetration;
    public float ContactX;
    public float ContactY;
    public float Restitution;
    public float Friction;
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct DistanceJoint2D : IEquatable<DistanceJoint2D>
{
    public Glacier.Game.Ecs.Entity EntityA;
    public Glacier.Game.Ecs.Entity EntityB;
    public float RestLength;
    public float Compliance;

    public DistanceJoint2D(Glacier.Game.Ecs.Entity entityA, Glacier.Game.Ecs.Entity entityB, float restLength, float compliance = 0f)
    {
        EntityA = entityA;
        EntityB = entityB;
        RestLength = restLength;
        Compliance = compliance;
    }

    public bool Equals(DistanceJoint2D other) =>
        EntityA.Equals(other.EntityA) && EntityB.Equals(other.EntityB) &&
        RestLength.Equals(other.RestLength) && Compliance.Equals(other.Compliance);
}
