using System.Collections;
using System.Collections.Generic;
using Project.Content;
using Project.Core.Interaction;
using Project.Definitions.Input;
using Project.Player;
using Project.Player.Interaction;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Project.UI.Interaction
{
/// <summary>
/// Event-driven interaction prompt widget. Subscribes to <see cref="PlayerInteractor.OnPromptStateChanged"/>
/// (zero per-frame polling/allocations). Displays dedicated key/gamepad Sprite icons via <see cref="InputGlyphLibrary"/>
/// when Image slots or a dynamic <see cref="InteractionPromptRowUI"/> template are assigned, and falls back
/// gracefully to "[F] Label" text in the existing two-slot UIRoot.prefab layout.
/// </summary>
public class InteractionPromptUI : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private GameObject _rootContainer;
    [SerializeField] private CanvasGroup _canvasGroup;
    [SerializeField] private GameObject _promptTextContainer;
    [SerializeField] private TMP_Text _promptText;
    [SerializeField] private GameObject _holdPromptTextContainer;
    [SerializeField] private TMP_Text _holdPromptText;
    [SerializeField] private GameObject _progressBarContainer;
    [SerializeField] private Image _progressBarFill;

    [Header("Key Icons (Option 2 — Dedicated UI Images)")]
    [Tooltip("Optional override. Leave null to automatically use GameContent.InputGlyphs.")]
    [SerializeField] private InputGlyphLibrary _glyphLibrary;
    [Tooltip("Use Kenney outline-style key sprites instead of filled sprites.")]
    [SerializeField] private bool _preferOutlineSprites;
    [Tooltip("Optional Image placed next to the Press prompt text. When assigned, replaces '[F]' with the live Sprite.")]
    [SerializeField] private Image _pressKeyIcon;
    [Tooltip("Optional Image placed next to the Hold prompt text. When assigned, replaces '[Hold F]' with the live Sprite.")]
    [SerializeField] private Image _holdKeyIcon;

    [Header("Optional Dynamic Action Rows (HUD Teammate Opt-In)")]
    [Tooltip("When Container + Row Prefab (or Template) are assigned, renders all InteractionOption rows dynamically.")]
    [SerializeField] private Transform _actionRowsContainer;
    [SerializeField] private InteractionPromptRowUI _dynamicRowPrefab;
    [SerializeField] private TMP_Text _actionRowTemplate;

    [Header("Optional Secondary Text")]
    [SerializeField] private TMP_Text _targetNameText;
    [SerializeField] private TMP_Text _subtextText;

    [Header("Colors & Styling")]
    [SerializeField] private Color _enabledPromptColor = Color.white;
    [SerializeField] private Color _disabledPromptColor = new(0.65f, 0.65f, 0.65f, 0.75f);
    [SerializeField] private Color _disabledReasonColor = new(1f, 0.35f, 0.35f, 1f);

    private readonly List<InteractionPromptRowUI> _pooledDynamicRows = new(4);
    private readonly List<TMP_Text> _pooledTextRows = new(4);
    private PlayerInteractor _interactor;
    private string _disabledReasonHex;
    private Coroutine _shakeRoutine;
    private Transform _shakeTarget;
    private Vector3 _shakeOrigin;

    private bool UsesDynamicRowPrefabs => _actionRowsContainer && _dynamicRowPrefab;
    private bool UsesDynamicTextRows => _actionRowsContainer && !_dynamicRowPrefab && _actionRowTemplate;

    private void Awake()
    {
        CacheDisabledColorHex();
        if (_actionRowTemplate)
            _actionRowTemplate.gameObject.SetActive(false);
        if (_dynamicRowPrefab && _dynamicRowPrefab.gameObject.scene.IsValid())
            _dynamicRowPrefab.gameObject.SetActive(false);
    }

    private void OnValidate()
    {
        CacheDisabledColorHex();
    }

    private void OnEnable()
    {
        CacheDisabledColorHex();
        HidePrompt();

        if (LocalPlayerContext.HasLocalPlayer && LocalPlayerContext.Player)
            BindInteractor(LocalPlayerContext.Player.Interactor);

        LocalPlayerContext.OnLocalPlayerSpawned += HandleLocalPlayerSpawned;
        LocalPlayerContext.OnLocalPlayerDespawned += HandleLocalPlayerDespawned;
    }

    private void OnDisable()
    {
        LocalPlayerContext.OnLocalPlayerSpawned -= HandleLocalPlayerSpawned;
        LocalPlayerContext.OnLocalPlayerDespawned -= HandleLocalPlayerDespawned;

        UnbindInteractor();
        HidePrompt();
    }

    private void HandleLocalPlayerSpawned(PlayerFacade player)
    {
        if (player)
            BindInteractor(player.Interactor);
    }

    private void HandleLocalPlayerDespawned(PlayerFacade player)
    {
        UnbindInteractor();
        HidePrompt();
    }

    public void BindInteractor(PlayerInteractor playerInteractor)
    {
        if (_interactor == playerInteractor)
            return;

        UnbindInteractor();

        if (!playerInteractor)
            return;

        _interactor = playerInteractor;
        _interactor.OnPromptStateChanged += HandlePromptStateChanged;
        _interactor.OnHoldProgressChanged += HandleHoldProgressChanged;
        _interactor.OnInteractionDenied += HandleInteractionDenied;

        HandlePromptStateChanged(_interactor.CurrentPrompt);
        HandleHoldProgressChanged(_interactor.CurrentHoldProgress);
    }

    private void UnbindInteractor()
    {
        if (_interactor)
        {
            _interactor.OnPromptStateChanged -= HandlePromptStateChanged;
            _interactor.OnHoldProgressChanged -= HandleHoldProgressChanged;
            _interactor.OnInteractionDenied -= HandleInteractionDenied;
            _interactor = null;
        }
    }

    public void ApplyPromptSnapshot(in InteractionPromptSnapshot state)
    {
        HandlePromptStateChanged(state);
    }

    private void HandlePromptStateChanged(InteractionPromptSnapshot state)
    {
        if (!state.HasTarget || state.Options == null || state.Options.Count == 0)
        {
            HidePrompt();
            return;
        }

        RenderHeader(state);

        Sprite keySprite = ResolveKeySprite(state);

        if (UsesDynamicRowPrefabs)
            RenderDynamicRowPrefabs(state, keySprite);
        else if (UsesDynamicTextRows)
            RenderDynamicTextRows(state);
        else
            RenderLegacyTwoSlots(state, keySprite);

        HandleHoldProgressChanged(state.HoldProgress);
        SetRootVisibility(true);
    }

    private Sprite ResolveKeySprite(in InteractionPromptSnapshot state)
    {
        var library = _glyphLibrary ? _glyphLibrary : GameContent.InputGlyphs;
        if (!library)
            return null;

        return library.TryGetSprite(state.InputPrompt, out Sprite sprite, _preferOutlineSprites)
            ? sprite
            : null;
    }

    private void RenderHeader(in InteractionPromptSnapshot state)
    {
        bool hasTargetName = !string.IsNullOrEmpty(state.TargetName);
        if (_targetNameText)
        {
            _targetNameText.gameObject.SetActive(hasTargetName);
            if (hasTargetName)
            {
                _targetNameText.text = state.TargetName;
                _targetNameText.color = state.AccentColor != default && state.AccentColor.a > 0.01f
                    ? state.AccentColor
                    : Color.white;
            }
        }

        bool hasSubtext = !string.IsNullOrEmpty(state.Subtext);
        if (_subtextText)
        {
            _subtextText.gameObject.SetActive(hasSubtext);
            if (hasSubtext)
                _subtextText.text = state.Subtext;
        }
    }

    private void RenderDynamicRowPrefabs(in InteractionPromptSnapshot state, Sprite keySprite)
    {
        if (_promptTextContainer) _promptTextContainer.SetActive(false);
        if (_holdPromptTextContainer) _holdPromptTextContainer.SetActive(false);

        int count = state.Options.Count;
        while (_pooledDynamicRows.Count < count)
        {
            var row = Instantiate(_dynamicRowPrefab, _actionRowsContainer);
            _pooledDynamicRows.Add(row);
        }

        for (int i = 0; i < _pooledDynamicRows.Count; i++)
        {
            var row = _pooledDynamicRows[i];
            if (!row) continue;

            bool active = i < count;
            row.gameObject.SetActive(active);
            if (active)
            {
                row.Bind(
                    state.Options[i],
                    state.KeyDisplayName,
                    keySprite,
                    _enabledPromptColor,
                    _disabledPromptColor,
                    _disabledReasonHex);
            }
        }
    }

    private void RenderDynamicTextRows(in InteractionPromptSnapshot state)
    {
        if (_promptTextContainer) _promptTextContainer.SetActive(false);
        if (_holdPromptTextContainer) _holdPromptTextContainer.SetActive(false);

        int count = state.Options.Count;
        while (_pooledTextRows.Count < count)
        {
            var row = Instantiate(_actionRowTemplate, _actionRowsContainer);
            _pooledTextRows.Add(row);
        }

        for (int i = 0; i < _pooledTextRows.Count; i++)
        {
            var row = _pooledTextRows[i];
            if (!row) continue;

            bool active = i < count;
            row.gameObject.SetActive(active);
            if (active)
                ApplyOptionText(row, state.Options[i], state.KeyDisplayName, hasDedicatedIcon: false);
        }
    }

    private void RenderLegacyTwoSlots(in InteractionPromptSnapshot state, Sprite keySprite)
    {
        bool hasPress = false;
        bool hasHold = false;
        InteractionOptionSnapshot pressOption = default;
        InteractionOptionSnapshot holdOption = default;

        for (int i = 0; i < state.Options.Count; i++)
        {
            var opt = state.Options[i];
            if (opt.Trigger == InteractionTrigger.Press && !hasPress)
            {
                hasPress = true;
                pressOption = opt;
            }
            else if (opt.Trigger == InteractionTrigger.Hold && !hasHold)
            {
                hasHold = true;
                holdOption = opt;
            }
        }

        UpdateLegacySlot(_promptTextContainer, _promptText, _pressKeyIcon, hasPress, pressOption, state.KeyDisplayName, keySprite);
        UpdateLegacySlot(_holdPromptTextContainer, _holdPromptText, _holdKeyIcon, hasHold, holdOption, state.KeyDisplayName, keySprite);
    }

    private void UpdateLegacySlot(
        GameObject container,
        TMP_Text text,
        Image icon,
        bool visible,
        in InteractionOptionSnapshot option,
        string keyDisplayName,
        Sprite keySprite)
    {
        if (!container) return;
        container.SetActive(visible);
        if (!visible) return;

        bool showIcon = icon && keySprite;
        if (icon)
        {
            icon.gameObject.SetActive(showIcon);
            if (showIcon)
            {
                icon.sprite = keySprite;
                icon.preserveAspect = true;
                icon.color = option.IsEnabled ? _enabledPromptColor : _disabledPromptColor;
            }
        }

        if (text)
            ApplyOptionText(text, option, keyDisplayName, showIcon);
    }

    private void ApplyOptionText(TMP_Text text, in InteractionOptionSnapshot option, string keyDisplayName, bool hasDedicatedIcon)
    {
        string prompt = hasDedicatedIcon
            ? option.FormatVerbOnly()
            : option.FormatPrompt(keyDisplayName);

        if (!option.IsEnabled && !string.IsNullOrEmpty(option.DisabledReason))
            prompt += $" <color=#{_disabledReasonHex}>({option.DisabledReason})</color>";

        text.text = prompt;
        text.color = option.IsEnabled ? _enabledPromptColor : _disabledPromptColor;
    }

    private void HandleHoldProgressChanged(float progress)
    {
        float clamped = Mathf.Clamp01(progress);
        if (_progressBarFill)
            _progressBarFill.fillAmount = clamped;

        if (_progressBarContainer)
            _progressBarContainer.SetActive(clamped > 0f);

        for (int i = 0; i < _pooledDynamicRows.Count; i++)
        {
            var row = _pooledDynamicRows[i];
            if (row && row.gameObject.activeSelf)
                row.SetHoldProgress(clamped);
        }
    }

    private void HandleInteractionDenied(IInteractable target, InteractionOption option, string reason)
    {
        if (!gameObject.activeInHierarchy) return;

        StopShake();
        Transform shakeTarget = null;
        if ((UsesDynamicRowPrefabs || UsesDynamicTextRows) && _actionRowsContainer) shakeTarget = _actionRowsContainer;
        else if (option.Trigger == InteractionTrigger.Hold && _holdPromptTextContainer) shakeTarget = _holdPromptTextContainer.transform;
        else if (_promptTextContainer) shakeTarget = _promptTextContainer.transform;
        else if (_rootContainer) shakeTarget = _rootContainer.transform;

        if (shakeTarget)
            _shakeRoutine = StartCoroutine(DoShake(shakeTarget));
    }

    private IEnumerator DoShake(Transform tr)
    {
        Vector3 origPos = tr.localPosition;
        _shakeTarget = tr;
        _shakeOrigin = origPos;
        float elapsed = 0f;
        const float duration = 0.18f;
        const float magnitude = 6f;

        while (tr && elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float xOffset = Mathf.Sin(elapsed * 50f) * magnitude * (1f - (elapsed / duration));
            tr.localPosition = new Vector3(origPos.x + xOffset, origPos.y, origPos.z);
            yield return null;
        }

        if (tr) tr.localPosition = origPos;
        _shakeRoutine = null;
        _shakeTarget = null;
    }

    private void StopShake()
    {
        if (_shakeRoutine != null) StopCoroutine(_shakeRoutine);
        if (_shakeTarget) _shakeTarget.localPosition = _shakeOrigin;
        _shakeRoutine = null;
        _shakeTarget = null;
    }

    private void HidePrompt()
    {
        if (_promptTextContainer) _promptTextContainer.SetActive(false);
        if (_holdPromptTextContainer) _holdPromptTextContainer.SetActive(false);
        if (_pressKeyIcon) _pressKeyIcon.gameObject.SetActive(false);
        if (_holdKeyIcon) _holdKeyIcon.gameObject.SetActive(false);
        if (_progressBarContainer) _progressBarContainer.SetActive(false);
        if (_progressBarFill) _progressBarFill.fillAmount = 0f;
        if (_targetNameText) _targetNameText.gameObject.SetActive(false);
        if (_subtextText) _subtextText.gameObject.SetActive(false);

        for (int i = 0; i < _pooledDynamicRows.Count; i++)
        {
            if (_pooledDynamicRows[i])
                _pooledDynamicRows[i].gameObject.SetActive(false);
        }

        for (int i = 0; i < _pooledTextRows.Count; i++)
        {
            if (_pooledTextRows[i])
                _pooledTextRows[i].gameObject.SetActive(false);
        }

        StopShake();
        SetRootVisibility(false);
    }

    private void SetRootVisibility(bool visible)
    {
        if (_canvasGroup)
        {
            _canvasGroup.alpha = visible ? 1f : 0f;
            _canvasGroup.blocksRaycasts = visible;
            _canvasGroup.interactable = visible;
        }

        if (_rootContainer && _rootContainer != gameObject && _rootContainer.activeSelf != visible)
            _rootContainer.SetActive(visible);
    }

    private void CacheDisabledColorHex()
    {
        _disabledReasonHex = ColorUtility.ToHtmlStringRGB(_disabledReasonColor);
    }
}
}
