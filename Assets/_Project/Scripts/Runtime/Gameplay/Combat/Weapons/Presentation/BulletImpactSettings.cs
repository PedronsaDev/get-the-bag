using UnityEngine;

namespace Project.Combat.Presentation
{
[CreateAssetMenu(menuName = "Combat/Bullet Impact Settings", fileName = "BulletImpactSettings")]
public sealed class BulletImpactSettings : ScriptableObject
{
    [Header("Sparks")]
    [Tooltip("Particle prefab played where a bullet hits the world. Its root needs a ParticleSystem.")]
    [SerializeField] private GameObject _sparkPrefab;
    [SerializeField, Min(1)] private int _sparkPoolSize = 16;

    [Header("Bullet Holes")]
    [Tooltip("Materials using the URP Decal shader graph. One is picked at random per hit.")]
    [SerializeField] private Material[] _bulletHoleMaterials;
    [SerializeField, Min(1)] private int _maxDecals = 80;
    [SerializeField, Min(0.01f)] private float _holeSizeMin = 0.08f;
    [SerializeField, Min(0.01f)] private float _holeSizeMax = 0.14f;
    [Tooltip("How deep the projection box reaches into the surface. Larger covers more uneven geometry.")]
    [SerializeField, Min(0.01f)] private float _projectionDepth = 0.1f;
    [SerializeField, Min(1f)] private float _decalDrawDistance = 40f;

    [Header("Surface Probe")]
    [Tooltip("Layers checked to tell world geometry from damageable targets (no hole on characters).")]
    [SerializeField] private LayerMask _surfaceMask = ~0;

    public GameObject SparkPrefab => _sparkPrefab;
    public int SparkPoolSize => _sparkPoolSize;
    public Material[] BulletHoleMaterials => _bulletHoleMaterials;
    public int MaxDecals => _maxDecals;
    public float HoleSizeMin => _holeSizeMin;
    public float HoleSizeMax => Mathf.Max(_holeSizeMin, _holeSizeMax);
    public float ProjectionDepth => _projectionDepth;
    public float DecalDrawDistance => _decalDrawDistance;
    public LayerMask SurfaceMask => _surfaceMask;
}
}
