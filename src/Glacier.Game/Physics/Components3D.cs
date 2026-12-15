namespace Glacier.Game.Physics;

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Glacier.Game.Ecs;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Transform3D : IEquatable<Transform3D>
{
    public Vector3 Position;
    public Quaternion Rotation;
    public Vector3 Scale;

    public static Transform3D Identity => new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    public Transform3D(Vector3 position)
        : this(position, Quaternion.Identity, Vector3.One)
    {
    }

    public Transform3D(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        Position = position;
        Rotation = rotation;
        Scale = scale;
    }

    public Matrix4x4 ToMatrix() =>
        Matrix4x4.CreateScale(Scale) *
        Matrix4x4.CreateFromQuaternion(Rotation) *
        Matrix4x4.CreateTranslation(Position);

    public bool Equals(Transform3D other) =>
        Position.Equals(other.Position) && Rotation.Equals(other.Rotation) && Scale.Equals(other.Scale);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct LocalToWorld3D : IEquatable<LocalToWorld3D>
{
    public Matrix4x4 Value;

    public LocalToWorld3D(Matrix4x4 value) => Value = value;
    public bool Equals(LocalToWorld3D other) => Value.Equals(other.Value);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Parent : IEquatable<Parent>
{
    public Entity Entity;

    public Parent(Entity parent) => Entity = parent;
    public bool Equals(Parent other) => Entity.Equals(other.Entity);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Velocity3D : IEquatable<Velocity3D>
{
    public Vector3 Value;

    public Velocity3D(float x, float y, float z) => Value = new Vector3(x, y, z);
    public Velocity3D(Vector3 value) => Value = value;
    public bool Equals(Velocity3D other) => Value.Equals(other.Value);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct AABB3D : IEquatable<AABB3D>
{
    public Vector3 Min;
    public Vector3 Max;

    public AABB3D(Vector3 min, Vector3 max)
    {
        Min = min;
        Max = max;
    }

    public static AABB3D FromCenterAndExtents(Vector3 center, Vector3 halfExtents) =>
        new(center - halfExtents, center + halfExtents);

    public AABB3D Translated(Vector3 offset) => new(Min + offset, Max + offset);

    public bool Overlaps(in AABB3D other) =>
        Min.X <= other.Max.X && Max.X >= other.Min.X &&
        Min.Y <= other.Max.Y && Max.Y >= other.Min.Y &&
        Min.Z <= other.Max.Z && Max.Z >= other.Min.Z;

    public bool Contains(in AABB3D other) =>
        Min.X <= other.Min.X && Max.X >= other.Max.X &&
        Min.Y <= other.Min.Y && Max.Y >= other.Max.Y &&
        Min.Z <= other.Min.Z && Max.Z >= other.Max.Z;

    public static AABB3D Union(in AABB3D a, in AABB3D b) =>
        new(Vector3.Min(a.Min, b.Min), Vector3.Max(a.Max, b.Max));

    public float SurfaceArea
    {
        get
        {
            Vector3 d = Max - Min;
            return 2f * (d.X * d.Y + d.Y * d.Z + d.Z * d.X);
        }
    }

    public bool Equals(AABB3D other) => Min.Equals(other.Min) && Max.Equals(other.Max);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SphereCollider3D : IEquatable<SphereCollider3D>
{
    public float Radius;

    public SphereCollider3D(float radius) => Radius = radius;
    public bool Equals(SphereCollider3D other) => Radius.Equals(other.Radius);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct RigidBody3D : IEquatable<RigidBody3D>
{
    public float Mass;
    public float InvMass;
    public float Restitution;
    public float Drag;
    public byte IsStatic;

    public RigidBody3D(float mass, float restitution = 0.5f, float drag = 0.01f, bool isStatic = false)
    {
        Mass = mass;
        InvMass = (isStatic || mass <= 0f) ? 0f : 1f / mass;
        Restitution = restitution;
        Drag = drag;
        IsStatic = (byte)(isStatic ? 1 : 0);
    }

    public static RigidBody3D Dynamic(float mass = 1f, float restitution = 0.5f, float drag = 0.01f) =>
        new(mass, restitution, drag, false);

    public static RigidBody3D Static(float restitution = 0.5f) =>
        new(0f, restitution, 0f, true);

    public bool Equals(RigidBody3D other) =>
        Mass.Equals(other.Mass) && InvMass.Equals(other.InvMass) &&
        Restitution.Equals(other.Restitution) && Drag.Equals(other.Drag) && IsStatic == other.IsStatic;
}
