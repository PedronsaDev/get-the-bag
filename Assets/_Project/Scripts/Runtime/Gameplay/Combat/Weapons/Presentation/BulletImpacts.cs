using System.Collections.Generic;
using Project.Combat.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Project.Combat.Presentation
{
/// <summary>
/// Cosmetic bullet impacts: a spark burst and a pooled decal hole where a shot ends on world geometry.
/// Hits on damageable targets get neither. Configured by Resources/VFX/BulletImpactSettings.
/// </summary>
public sealed class BulletImpacts : MonoBehaviour
{
    private const string SETTINGS_PATH = "VFX/BulletImpactSettings";
    private const float SURFACE_OFFSET = 0.02f;
    private const float PROBE_BACKOFF = 0.05f;
    private const float PROBE_DEPTH = 0.15f;
    private const float MIN_NORMAL_SQR_MAGNITUDE = 0.5f;

    private struct PendingImpact
    {
        public Vector3 Point;
        public Vector3 Normal;
        public float SpawnAt;
    }

    private struct SparkSlot
    {
        public ParticleSystem Particles;
        public float FreeAt;
    }

    private static BulletImpacts _instance;

    private readonly List<PendingImpact> _pending = new(16);
    private readonly List<SparkSlot> _sparks = new(16);
    private DecalProjector[] _decals;
    private int _nextDecal;
    private BulletImpactSettings _settings;

    public static void Spawn(Vector3 point, Vector3 normal, float delaySeconds)
    {
        if (!Application.isPlaying || normal.sqrMagnitude < MIN_NORMAL_SQR_MAGNITUDE) return;

        if (!_instance) _instance = Create();
        if (!_instance._settings) return;

        _instance._pending.Add(new PendingImpact
        {
            Point = point,
            Normal = normal.normalized,
            SpawnAt = Time.time + Mathf.Max(0f, delaySeconds)
        });
    }

    private static BulletImpacts Create()
    {
        var go = new GameObject("[BulletImpacts]");
        DontDestroyOnLoad(go);
        return go.AddComponent<BulletImpacts>();
    }

    private void Awake()
    {
        _settings = Resources.Load<BulletImpactSettings>(SETTINGS_PATH);
        if (!_settings)
        {
            Debug.LogWarning($"BulletImpacts: missing settings at Resources/{SETTINGS_PATH}; impacts disabled.");
            return;
        }

        _decals = new DecalProjector[_settings.MaxDecals];
    }

    private void Update()
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (_pending[i].SpawnAt > Time.time) continue;

            Impact(_pending[i]);
            _pending[i] = _pending[^1];
            _pending.RemoveAt(_pending.Count - 1);
        }
    }

    private void Impact(in PendingImpact impact)
    {
        if (!TryFindWorldSurface(impact, out Collider surface)) return;

        PlaySparks(impact.Point, impact.Normal);
        PlaceBulletHole(impact.Point, impact.Normal, surface);
    }

    // A missed probe means the surface moved or vanished, so it counts as world and gets no parent body.
    private bool TryFindWorldSurface(in PendingImpact impact, out Collider surface)
    {
        surface = null;
        Vector3 probeStart = impact.Point + impact.Normal * PROBE_BACKOFF;

        bool found = Physics.Raycast(probeStart, -impact.Normal, out RaycastHit hit, PROBE_DEPTH,
            _settings.SurfaceMask, QueryTriggerInteraction.Ignore);
        if (!found) return true;

        if (hit.collider.GetComponentInParent<IDamageable>() != null) return false;

        surface = hit.collider;
        return true;
    }

    private void PlaySparks(Vector3 point, Vector3 normal)
    {
        if (!_settings.SparkPrefab) return;

        ParticleSystem particles = AcquireSparks();
        if (!particles) return;

        particles.transform.SetPositionAndRotation(point + normal * SURFACE_OFFSET, Quaternion.LookRotation(normal));
        particles.Clear(true);
        particles.Play(true);
    }

    private ParticleSystem AcquireSparks()
    {
        for (int i = 0; i < _sparks.Count; i++)
        {
            if (_sparks[i].FreeAt > Time.time) continue;
            return Reserve(i);
        }

        if (_sparks.Count >= _settings.SparkPoolSize) return null;

        var instance = Instantiate(_settings.SparkPrefab, transform);
        var particles = instance.GetComponent<ParticleSystem>();
        if (!particles)
        {
            Debug.LogWarning("BulletImpacts: spark prefab root has no ParticleSystem.", instance);
            Destroy(instance);
            return null;
        }

        _sparks.Add(new SparkSlot { Particles = particles });
        return Reserve(_sparks.Count - 1);
    }

    private ParticleSystem Reserve(int index)
    {
        var slot = _sparks[index];
        var main = slot.Particles.main;
        slot.FreeAt = Time.time + main.duration + main.startLifetime.constantMax;
        _sparks[index] = slot;
        return slot.Particles;
    }

    private void PlaceBulletHole(Vector3 point, Vector3 normal, Collider surface)
    {
        var materials = _settings.BulletHoleMaterials;
        if (materials == null || materials.Length == 0) return;

        Material material = materials[Random.Range(0, materials.Length)];
        if (!material) return;

        DecalProjector decal = AcquireDecal();
        float size = Random.Range(_settings.HoleSizeMin, _settings.HoleSizeMax);
        float depth = _settings.ProjectionDepth;

        // Holes on moving bodies are parented so they travel with the prop; the rest stay under the pool root.
        bool followsBody = surface && surface.attachedRigidbody;
        decal.transform.SetParent(followsBody ? surface.transform : transform, true);
        decal.transform.SetPositionAndRotation(
            point + normal * SURFACE_OFFSET,
            Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));

        decal.material = material;
        decal.size = new Vector3(size, size, depth);
        decal.pivot = new Vector3(0f, 0f, depth * 0.5f);
        decal.drawDistance = _settings.DecalDrawDistance;
        decal.gameObject.SetActive(true);
    }

    // Ring buffer: once full, the oldest hole is recycled. A slot destroyed with its parent prop is rebuilt.
    private DecalProjector AcquireDecal()
    {
        int index = _nextDecal;
        _nextDecal = (_nextDecal + 1) % _decals.Length;

        if (!_decals[index])
        {
            var go = new GameObject("BulletHole");
            go.SetActive(false);
            _decals[index] = go.AddComponent<DecalProjector>();
        }

        _decals[index].gameObject.SetActive(false);
        return _decals[index];
    }

    private void OnDestroy()
    {
        if (_instance == this) _instance = null;
    }
}
}
