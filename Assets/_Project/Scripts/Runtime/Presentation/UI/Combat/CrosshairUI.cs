using System;
using PrimeTween;
using Project.Combat.Weapons;
using Project.Core;
using Project.Player;
using Project.Player.Combat;
using UnityEngine;

namespace Project.UI.Combat
{
/// <summary>
/// Drives the crosshair: picks a <see cref="CrosshairStyle"/> (per weapon if set), builds it, then widens it with
/// live weapon spread and per-shot pulse. Children authored in the prefab are hidden; the style replaces them.
/// </summary>
public class CrosshairUI : MonoBehaviour
{
    [Serializable]
    private struct WeaponStyleOverride
    {
        [SerializeField] private string _weaponId;
        [SerializeField] private CrosshairStyle _style;

        public string WeaponId => _weaponId;
        public CrosshairStyle Style => _style;
    }

    private const float ADS_FADE_SECONDS = 0.1f;

    [Header("References")]
    [SerializeField] private PlayerWeaponEventChannel _weaponEventChannel;
    [SerializeField] private CanvasGroup _canvasGroup;

    [Header("Styles")]
    [Tooltip("Used when the equipped weapon has no override below. Empty falls back to a plain four-line cross.")]
    [SerializeField] private CrosshairStyle _defaultStyle;
    [SerializeField] private WeaponStyleOverride[] _weaponStyles = Array.Empty<WeaponStyleOverride>();

    private CrosshairRenderer _renderer;
    private CrosshairStyle _fallbackStyle;
    private CrosshairStyle _style;
    private Color? _tint;
    private PlayerWeaponController _weapon;
    private Canvas _rootCanvas;
    private float _spreadGap;
    private float _pulse;

    public void SetDefaultStyle(CrosshairStyle style)
    {
        _defaultStyle = style;
        ApplyStyle(ResolveStyle(CurrentWeaponId()));
    }

    // Player colour preference. Null goes back to each style's own colour.
    public void SetTint(Color? tint)
    {
        _tint = tint;
        Rebuild();
    }

    private void Awake()
    {
        var canvas = GetComponentInParent<Canvas>();
        _rootCanvas = canvas ? canvas.rootCanvas : null;

        HidePrefabAuthoredChildren();
        _renderer = new CrosshairRenderer(transform);
        HitMarkerUI.Create(transform);
    }

    private void OnEnable()
    {
        _weaponEventChannel.OnADSStarted += HandleADSStarted;
        _weaponEventChannel.OnADSEnded += HandleADSEnded;
        LocalPlayerContext.OnLocalPlayerSpawned += BindPlayer;
        LocalPlayerContext.OnLocalPlayerDespawned += HandlePlayerDespawned;
        BindPlayer(LocalPlayerContext.Player);
        ApplyStyle(ResolveStyle(CurrentWeaponId()));
    }

    // The channel is a ScriptableObject that outlives this scene, so it must drop the handlers or it keeps calling a destroyed UI.
    private void OnDisable()
    {
        _weaponEventChannel.OnADSStarted -= HandleADSStarted;
        _weaponEventChannel.OnADSEnded -= HandleADSEnded;
        LocalPlayerContext.OnLocalPlayerSpawned -= BindPlayer;
        LocalPlayerContext.OnLocalPlayerDespawned -= HandlePlayerDespawned;
        Unbind();
        SubscribeStyle(null);
        _style = null;
    }

    private void OnDestroy()
    {
        if (_fallbackStyle) Destroy(_fallbackStyle);
    }

    private void Update()
    {
        if (!_style) return;

        float deltaTime = Time.unscaledDeltaTime;
        float targetGap = _weapon ? SpreadToCanvasPixels(_weapon.CurrentSpreadDegrees) * _style.SpreadResponse : 0f;
        float speed = targetGap > _spreadGap ? _style.ExpandSpeed : _style.ContractSpeed;
        _spreadGap = Mathf.Lerp(_spreadGap, targetGap, 1f - Mathf.Exp(-speed * deltaTime));
        _pulse *= Mathf.Exp(-_style.PulseRecovery * deltaTime);

        _renderer.Layout(Mathf.Min(_spreadGap + _pulse, _style.MaxExtraGap));
    }

    private void HidePrefabAuthoredChildren()
    {
        foreach (Transform child in transform)
            child.gameObject.SetActive(false);
    }

    private void BindPlayer(PlayerFacade player)
    {
        Unbind();
        _weapon = player ? player.WeaponController : null;
        if (!_weapon) return;

        _weapon.OnEquipmentChanged += HandleEquipmentChanged;
        _weapon.OnShotAccepted += HandleShotAccepted;
        ApplyStyle(ResolveStyle(CurrentWeaponId()));
    }

    private void HandlePlayerDespawned(PlayerFacade player)
    {
        Unbind();
    }

    private void Unbind()
    {
        if (!_weapon) return;

        _weapon.OnEquipmentChanged -= HandleEquipmentChanged;
        _weapon.OnShotAccepted -= HandleShotAccepted;
        _weapon = null;
    }

    private void HandleEquipmentChanged(WeaponEquipmentState state)
    {
        ApplyStyle(ResolveStyle(state.ActiveWeapon.WeaponId));
    }

    private void HandleShotAccepted(WeaponShot shot)
    {
        if (_style) _pulse += _style.ShotPulse;
    }

    private string CurrentWeaponId() => _weapon ? _weapon.ConfirmedState.ActiveWeapon.WeaponId : null;

    private CrosshairStyle ResolveStyle(string weaponId)
    {
        if (!string.IsNullOrEmpty(weaponId))
        {
            for (int i = 0; i < _weaponStyles.Length; i++)
            {
                if (_weaponStyles[i].Style && _weaponStyles[i].WeaponId == weaponId)
                    return _weaponStyles[i].Style;
            }
        }

        if (_defaultStyle) return _defaultStyle;

        if (!_fallbackStyle) _fallbackStyle = CrosshairStyle.CreateFallback();
        return _fallbackStyle;
    }

    private void ApplyStyle(CrosshairStyle style)
    {
        if (style == _style) return;

        SubscribeStyle(style);
        _style = style;
        Rebuild();
    }

    // Editing a style asset in play mode raises Changed, so a design can be tuned live.
    private void SubscribeStyle(CrosshairStyle style)
    {
        if (_style) _style.Changed -= Rebuild;
        if (style) style.Changed += Rebuild;
    }

    private void Rebuild()
    {
        if (_renderer == null || !_style) return;

        _renderer.Build(_style, _tint);
        _pulse = 0f;
    }

    // Projects the spread cone onto the screen so the gap matches where bullets can really land.
    private float SpreadToCanvasPixels(float spreadDegrees)
    {
        var camera = LocalPlayerContext.MainCamera;
        if (!camera || spreadDegrees <= 0f) return 0f;

        float halfFov = camera.fieldOfView * 0.5f * Mathf.Deg2Rad;
        float screenPixels = Screen.height * 0.5f * Mathf.Tan(spreadDegrees * Mathf.Deg2Rad) / Mathf.Tan(halfFov);
        return _rootCanvas ? screenPixels / _rootCanvas.scaleFactor : screenPixels;
    }

    private void HandleADSStarted()
    {
        float opacity = _style ? _style.AdsOpacity : 0f;
        Tween.Alpha(_canvasGroup, opacity, ADS_FADE_SECONDS);
    }

    private void HandleADSEnded()
    {
        Tween.Alpha(_canvasGroup, 1f, ADS_FADE_SECONDS);
    }
}
}
