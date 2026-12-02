using PrimeTween;
using Project.Combat;
using Project.Combat.Core;
using Project.Player;
using PurrNet;
using UnityEngine;
using UnityEngine.UI;

namespace Project.UI.Combat
{
/// <summary>
/// Four diagonal ticks around the crosshair that flash when the local player's shot damages something.
/// Colour and size say what happened: normal, armor, critical or kill.
/// </summary>
public sealed class HitMarkerUI : MonoBehaviour
{
    private enum HitKind
    {
        Normal,
        Armor,
        Critical,
        Kill
    }

    private static readonly Vector2[] TickDirections =
    {
        new(1f, 1f), new(-1f, 1f), new(-1f, -1f), new(1f, -1f)
    };

    [Header("Colors")]
    [SerializeField] private Color _normalColor = Color.white;
    [SerializeField] private Color _armorColor = new(0.55f, 0.75f, 1f);
    [SerializeField] private Color _criticalColor = new(1f, 0.8f, 0.2f);
    [SerializeField] private Color _killColor = new(1f, 0.25f, 0.2f);

    [Header("Shape")]
    [SerializeField] private float _tickLength = 9f;
    [SerializeField] private float _tickWidth = 2.5f;
    [SerializeField] private float _tickOffset = 14f;

    [Header("Motion")]
    [Tooltip("Scale the marker starts at before settling to 1, per hit kind.")]
    [SerializeField] private float _normalPunch = 1.3f;
    [SerializeField] private float _killPunch = 1.8f;
    [SerializeField] private float _settleSeconds = 0.12f;
    [SerializeField] private float _holdSeconds = 0.05f;
    [SerializeField] private float _fadeSeconds = 0.2f;
    [SerializeField] private float _killFadeSeconds = 0.45f;

    private readonly Image[] _ticks = new Image[4];
    private RectTransform _root;
    private CanvasGroup _group;
    private Tween _scaleTween;
    private Tween _fadeTween;
    private PlayerID? _localOwner;

    public static HitMarkerUI Create(Transform parent)
    {
        var go = new GameObject("Hit Marker", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.AddComponent<HitMarkerUI>();
    }

    private void Awake()
    {
        _root = (RectTransform)transform;
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
        _root.anchoredPosition = Vector2.zero;
        _root.sizeDelta = Vector2.zero;

        // The crosshair fades out while aiming; the hit marker must stay visible, so it opts out of the parent group.
        _group = gameObject.AddComponent<CanvasGroup>();
        _group.ignoreParentGroups = true;
        _group.interactable = false;
        _group.blocksRaycasts = false;
        _group.alpha = 0f;

        BuildTicks();
    }

    private void OnEnable()
    {
        LocalPlayerContext.OnLocalPlayerSpawned += BindPlayer;
        LocalPlayerContext.OnLocalPlayerDespawned += HandlePlayerDespawned;
        DamageFeedbackBus.OnDamageConfirmed += HandleDamageConfirmed;
        BindPlayer(LocalPlayerContext.Player);
    }

    private void OnDisable()
    {
        LocalPlayerContext.OnLocalPlayerSpawned -= BindPlayer;
        LocalPlayerContext.OnLocalPlayerDespawned -= HandlePlayerDespawned;
        DamageFeedbackBus.OnDamageConfirmed -= HandleDamageConfirmed;
        _localOwner = null;
        _scaleTween.Stop();
        _fadeTween.Stop();
        _group.alpha = 0f;
    }

    private void BuildTicks()
    {
        for (int i = 0; i < _ticks.Length; i++)
        {
            var go = new GameObject("Tick", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(_root, false);
            rect.sizeDelta = new Vector2(_tickWidth, _tickLength);

            Vector2 direction = TickDirections[i].normalized;
            rect.anchoredPosition = direction * _tickOffset;
            rect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f);

            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            _ticks[i] = image;
        }
    }

    private void BindPlayer(PlayerFacade player)
    {
        _localOwner = player && player.WeaponController ? player.WeaponController.owner : null;
    }

    private void HandlePlayerDespawned(PlayerFacade player)
    {
        _localOwner = null;
    }

    private void HandleDamageConfirmed(DamageResult result)
    {
        if (!result.Applied || !IsFromLocalPlayer(result)) return;

        Show(Classify(result));
    }

    private bool IsFromLocalPlayer(in DamageResult result) =>
        _localOwner.HasValue && result.AttackerId.HasValue && result.AttackerId.Value == _localOwner.Value;

    private static HitKind Classify(in DamageResult result)
    {
        if (result.IsFatal) return HitKind.Kill;

        bool critical = result.IsCritical || result.Location is HitLocation.Head or HitLocation.WeakPoint;
        if (critical) return HitKind.Critical;

        bool absorbedByArmor = result.Location == HitLocation.ArmorPlating ||
                               (result.DamageToHealth <= 0f && result.DamageToShield > 0f);
        return absorbedByArmor ? HitKind.Armor : HitKind.Normal;
    }

    private void Show(HitKind kind)
    {
        bool isKill = kind == HitKind.Kill;
        SetColor(ColorFor(kind));

        _scaleTween.Stop();
        _fadeTween.Stop();

        _group.alpha = 1f;
        _scaleTween = Tween.Scale(_root, isKill ? _killPunch : _normalPunch, 1f, _settleSeconds, Ease.OutCubic);
        _fadeTween = Tween.Alpha(_group, 1f, 0f, isKill ? _killFadeSeconds : _fadeSeconds, Ease.InQuad,
            startDelay: _holdSeconds);
    }

    private Color ColorFor(HitKind kind) => kind switch
    {
        HitKind.Kill => _killColor,
        HitKind.Critical => _criticalColor,
        HitKind.Armor => _armorColor,
        _ => _normalColor
    };

    private void SetColor(Color color)
    {
        for (int i = 0; i < _ticks.Length; i++)
            _ticks[i].color = color;
    }
}
}
