using UnityEngine;

namespace Project.Definitions.Weapons
{
public readonly struct WeaponResolvedStats
{
    public int Damage { get; }
    public int MagazineSize { get; }
    public float ReloadDuration { get; }
    public float ReloadDurationEmpty { get; }
    public int FireRate { get; }
    public float FireRateSeconds => FireRate > 0 ? 60f / FireRate : 0.1f;
    public float Range { get; }

    public WeaponSpreadProfile Spread { get; }
    public WeaponRecoilProfile Recoil { get; }
    public float SpreadMultiplier { get; }
    public float RecoilMultiplier { get; }
    public float AdsSpeedMultiplier { get; }
    public float NoiseRadius { get; }
    public bool IsSuppressed { get; }
    public bool SuppressMuzzleFlash { get; }
    public AudioClip OverrideFireAudio { get; }

    public WeaponResolvedStats(
        int damage,
        int magazineSize,
        float reloadDuration,
        float reloadDurationEmpty,
        int fireRate,
        float range,
        WeaponSpreadProfile spread,
        WeaponRecoilProfile recoil,
        float spreadMultiplier = 1f,
        float recoilMultiplier = 1f,
        float adsSpeedMultiplier = 1f,
        float noiseRadius = WeaponDefinition.DefaultNoiseRadius,
        bool isSuppressed = false,
        bool suppressMuzzleFlash = false,
        AudioClip overrideFireAudio = null)
    {
        Damage = damage;
        MagazineSize = magazineSize;
        ReloadDuration = reloadDuration;
        ReloadDurationEmpty = reloadDurationEmpty;
        FireRate = fireRate;
        Range = range;
        Spread = spread;
        Recoil = recoil;
        SpreadMultiplier = spreadMultiplier;
        RecoilMultiplier = recoilMultiplier;
        AdsSpeedMultiplier = adsSpeedMultiplier;
        NoiseRadius = noiseRadius;
        IsSuppressed = isSuppressed;
        SuppressMuzzleFlash = suppressMuzzleFlash;
        OverrideFireAudio = overrideFireAudio;
    }
}
}
