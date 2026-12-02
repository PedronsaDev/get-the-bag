using Project.Definitions.Weapons;
using PurrNet;
using UnityEngine;

namespace Project.Combat.Weapons
{
public sealed class WeaponHitscan
{
    public WeaponShot Execute(WeaponDefinition definition, WeaponResolvedStats stats, Transform shooter,
        PlayerID? attacker, Vector3 origin, Vector3 direction)
    {
        HitscanResult result = HitscanUtility.FireRay(
            origin: origin,
            direction: direction,
            maxRange: stats.Range,
            hitMask: definition.HitMask,
            damage: stats.Damage,
            shooterRoot: shooter,
            attackerId: attacker);

        return new WeaponShot
        {
            WeaponId = definition.Id,
            Origin = result.Origin,
            Hit = result.Hit,
            EndPoint = result.EndPoint,
            HitNormal = result.HitNormal
        };
    }
}
}
