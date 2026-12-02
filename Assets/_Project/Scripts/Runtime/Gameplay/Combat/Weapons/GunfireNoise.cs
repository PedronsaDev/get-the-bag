using System;
using UnityEngine;

namespace Project.Combat.Weapons
{
public readonly struct GunfireNoiseEvent
{
    public Vector3 Origin { get; }
    public float Radius { get; }
    public bool IsSuppressed { get; }
    public GameObject Shooter { get; }

    public GunfireNoiseEvent(Vector3 origin, float radius, bool isSuppressed, GameObject shooter)
    {
        Origin = origin;
        Radius = radius;
        IsSuppressed = isSuppressed;
        Shooter = shooter;
    }
}

public static class GunfireNoise
{
    public const float DefaultLoudRadius = 35f;

    public static event Action<GunfireNoiseEvent> OnShot;
    public static event Action<Vector3, GameObject> OnPlayerShot;

    public static void Raise(Vector3 origin, float radius, bool isSuppressed, GameObject shooter)
    {
        float safeRadius = float.IsFinite(radius) && radius > 0f ? radius : DefaultLoudRadius;
        OnShot?.Invoke(new GunfireNoiseEvent(origin, safeRadius, isSuppressed, shooter));
        OnPlayerShot?.Invoke(origin, shooter);
    }

    public static void Raise(Vector3 origin, GameObject shooter)
        => Raise(origin, DefaultLoudRadius, false, shooter);
}
}
