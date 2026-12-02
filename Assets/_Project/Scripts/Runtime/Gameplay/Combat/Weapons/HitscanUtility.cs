using Project.Combat.Core;
using PurrNet;
using UnityEngine;

namespace Project.Combat.Weapons
{
public readonly struct HitscanResult
{
    public bool Hit { get; }
    public Vector3 Origin { get; }
    public Vector3 EndPoint { get; }
    public Vector3 HitNormal { get; }
    public Collider Collider { get; }
    public DamageResult DamageResult { get; }

    public HitscanResult(bool hit, Vector3 origin, Vector3 endPoint, Vector3 hitNormal, Collider collider, DamageResult damageResult)
    {
        Hit = hit;
        Origin = origin;
        EndPoint = endPoint;
        HitNormal = hitNormal;
        Collider = collider;
        DamageResult = damageResult;
    }
}

/// <summary>
/// Shared non-allocating hitscan raycast and cone-spread utility used by both Player weapons and AI combat.
/// </summary>
public static class HitscanUtility
{
    private static readonly RaycastHit[] HitBuffer = new RaycastHit[32];

    public static HitscanResult FireRay(
        Vector3 origin,
        Vector3 direction,
        float maxRange,
        LayerMask hitMask,
        float damage,
        Transform shooterRoot = null,
        PlayerID? attackerId = null,
        bool piercesArmor = false)
    {
        float sqrMag = direction.sqrMagnitude;
        Vector3 normalizedDir = sqrMag > 1e-6f ? direction / Mathf.Sqrt(sqrMag) : Vector3.forward;
        float safeRange = float.IsFinite(maxRange) && maxRange > 0f ? maxRange : 0.01f;

        int count = Physics.RaycastNonAlloc(origin, normalizedDir, HitBuffer, safeRange,
            hitMask, QueryTriggerInteraction.Collide);
        RaycastHit[] hits = HitBuffer;
        if (count == HitBuffer.Length)
        {
            hits = Physics.RaycastAll(origin, normalizedDir, safeRange, hitMask, QueryTriggerInteraction.Collide);
            count = hits.Length;
        }

        float nearest = float.PositiveInfinity;
        RaycastHit closest = default;
        IDamageable target = null;

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (!hit.collider || hit.distance >= nearest)
                continue;

            if (shooterRoot && hit.collider.transform.IsChildOf(shooterRoot))
                continue;

            IDamageable damageable = hit.collider.GetComponent<IDamageable>();
            if (hit.collider.isTrigger && damageable == null)
                continue;

            damageable ??= hit.collider.GetComponentInParent<IDamageable>();
            nearest = hit.distance;
            closest = hit;
            target = damageable;
        }

        bool didHit = closest.collider != null;
        Vector3 endPoint = didHit ? closest.point : origin + normalizedDir * safeRange;
        Vector3 hitNormal = didHit ? closest.normal : Vector3.up;

        DamageResult damageResult = default;
        if (target != null && float.IsFinite(damage) && damage > 0f)
        {
            damageResult = target.TakeDamage(new DamagePayload(
                amount: damage,
                location: HitLocation.Core,
                hitPoint: endPoint,
                hitNormal: hitNormal,
                impactDirection: normalizedDir,
                attackerId: attackerId,
                piercesArmor: piercesArmor));
        }

        return new HitscanResult(didHit, origin, endPoint, hitNormal, closest.collider, damageResult);
    }

    public static Vector3 ApplyConeSpread(Vector3 direction, float spreadAngleDegrees)
    {
        if (!float.IsFinite(spreadAngleDegrees) || spreadAngleDegrees <= 0.0001f)
            return direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;

        // Sqrt(random) gives uniform area distribution inside the cone disk.
        float radius = Mathf.Sqrt(Random.value);
        float angle = Random.value * Mathf.PI * 2f;
        return ApplyConeSpread(direction, spreadAngleDegrees, radius, angle);
    }

    public static Vector3 ApplyConeSpread(Vector3 direction, float spreadAngleDegrees, float normalizedRadius, float angleRadians)
    {
        Vector3 forward = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.forward;
        if (!float.IsFinite(spreadAngleDegrees) || spreadAngleDegrees <= 0.0001f || normalizedRadius <= 0f)
            return forward;

        float clampedDegrees = Mathf.Clamp(spreadAngleDegrees, 0f, 85f);
        float offsetMagnitude = Mathf.Tan(clampedDegrees * Mathf.Deg2Rad) * Mathf.Clamp01(normalizedRadius);

        Vector3 referenceUp = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.99f ? Vector3.right : Vector3.up;
        Vector3 right = Vector3.Cross(referenceUp, forward).normalized;
        Vector3 up = Vector3.Cross(forward, right);

        Vector3 offset = (right * Mathf.Cos(angleRadians) + up * Mathf.Sin(angleRadians)) * offsetMagnitude;
        return (forward + offset).normalized;
    }
}
}
