using Project.Content;
using Project.Core.Input;
using Project.Definitions.Input;
using Project.Player;
using Project.Player.Input;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Project.UI.Core
{
/// <summary>
/// Standalone UI icon widget that resolves any Player InputAction name (e.g. "Interact", "DropBag", "Reload")
/// to its live Keyboard/Xbox/PlayStation Sprite from <see cref="GameContent.InputGlyphs"/>, with optional text fallback.
/// </summary>
public class InputGlyphIconUI : MonoBehaviour
{
    [Header("Binding")]
    [SerializeField] private string _actionName = "Interact";
    [SerializeField] private InputGlyphLibrary _glyphLibraryOverride;
    [SerializeField] private bool _preferOutline;

    [Header("Visuals")]
    [SerializeField] private Image _iconImage;
    [SerializeField] private TMP_Text _fallbackLabel;

    private LocalPlayerInputProvider _inputProvider;

    private void Awake()
    {
        if (!_iconImage)
            _iconImage = GetComponent<Image>();
    }

    private void OnEnable()
    {
        if (LocalPlayerContext.HasLocalPlayer && LocalPlayerContext.Player)
            Bind(LocalPlayerContext.Player.InputProvider as LocalPlayerInputProvider);

        LocalPlayerContext.OnLocalPlayerSpawned += HandlePlayerSpawned;
        LocalPlayerContext.OnLocalPlayerDespawned += HandlePlayerDespawned;
        Refresh();
    }

    private void OnDisable()
    {
        LocalPlayerContext.OnLocalPlayerSpawned -= HandlePlayerSpawned;
        LocalPlayerContext.OnLocalPlayerDespawned -= HandlePlayerDespawned;
        Unbind();
    }

    public void SetActionName(string actionName)
    {
        _actionName = actionName;
        Refresh();
    }

    public void Refresh()
    {
        var prompt = _inputProvider
            ? _inputProvider.ResolveActionPrompt(_actionName)
            : InputControlPrompt.DefaultInteract;

        ApplyPrompt(prompt);
    }

    public void ApplyPrompt(in InputControlPrompt prompt)
    {
        var library = _glyphLibraryOverride ? _glyphLibraryOverride : GameContent.InputGlyphs;
        Sprite sprite = null;
        bool hasSprite = library && library.TryGetSprite(prompt, out sprite, _preferOutline);

        if (_iconImage)
        {
            _iconImage.enabled = hasSprite;
            if (hasSprite)
            {
                _iconImage.sprite = sprite;
                _iconImage.preserveAspect = true;
            }
        }

        if (_fallbackLabel)
        {
            _fallbackLabel.gameObject.SetActive(!hasSprite);
            if (!hasSprite)
                _fallbackLabel.text = $"[{prompt.DisplayName}]";
        }
    }

    private void HandlePlayerSpawned(PlayerFacade player)
    {
        if (player)
            Bind(player.InputProvider as LocalPlayerInputProvider);
    }

    private void HandlePlayerDespawned(PlayerFacade _)
    {
        Unbind();
    }

    private void Bind(LocalPlayerInputProvider provider)
    {
        if (_inputProvider == provider)
            return;

        Unbind();
        _inputProvider = provider;
        if (_inputProvider)
            _inputProvider.OnInteractPromptChanged += HandlePromptChanged;

        Refresh();
    }

    private void Unbind()
    {
        if (_inputProvider)
        {
            _inputProvider.OnInteractPromptChanged -= HandlePromptChanged;
            _inputProvider = null;
        }
    }

    private void HandlePromptChanged(InputControlPrompt _) => Refresh();
}
}
