using Project.Core.Interaction;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Project.UI.Interaction
{
/// <summary>
/// Reusable prompt row prefab component featuring a dedicated UI Image for the key/gamepad icon,
/// a clean TMP verb label, and an optional hold fill ring/bar.
/// </summary>
public class InteractionPromptRowUI : MonoBehaviour
{
    [SerializeField] private Image _keyIcon;
    [SerializeField] private TMP_Text _labelText;
    [SerializeField] private Image _holdFillRing;
    [SerializeField] private GameObject _holdBadge;

    public string OptionId { get; private set; }
    public InteractionTrigger Trigger { get; private set; }

    public void Bind(
        in InteractionOptionSnapshot option,
        string keyDisplayName,
        Sprite keySprite,
        Color enabledColor,
        Color disabledColor,
        string disabledReasonHex)
    {
        OptionId = option.Id;
        Trigger = option.Trigger;

        bool hasIcon = _keyIcon && keySprite;
        if (_keyIcon)
        {
            _keyIcon.gameObject.SetActive(hasIcon);
            if (hasIcon)
            {
                _keyIcon.sprite = keySprite;
                _keyIcon.preserveAspect = true;
                _keyIcon.color = option.IsEnabled ? enabledColor : disabledColor;
            }
        }

        if (_holdBadge)
            _holdBadge.SetActive(option.Trigger == InteractionTrigger.Hold);

        if (_labelText)
        {
            string text = hasIcon
                ? option.FormatVerbOnly()
                : option.FormatPrompt(keyDisplayName);

            if (!option.IsEnabled && !string.IsNullOrEmpty(option.DisabledReason))
                text += $" <color=#{disabledReasonHex}>({option.DisabledReason})</color>";

            _labelText.text = text;
            _labelText.color = option.IsEnabled ? enabledColor : disabledColor;
        }

        SetHoldProgress(0f);
    }

    public void SetHoldProgress(float progress)
    {
        if (!_holdFillRing)
            return;

        float clamped = Mathf.Clamp01(progress);
        _holdFillRing.fillAmount = clamped;
        _holdFillRing.enabled = Trigger == InteractionTrigger.Hold && clamped > 0f;
    }
}
}
