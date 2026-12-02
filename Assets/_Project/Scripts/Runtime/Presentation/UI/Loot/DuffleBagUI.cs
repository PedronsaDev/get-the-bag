using PrimeTween;
using Project.Player;
using Project.Player.Loot;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Project.UI.Loot
{
public class DuffleBagUI : MonoBehaviour
{
    [Header("Containers")] 
    [SerializeField] private GameObject _bagRootContainer;
    [SerializeField] private CanvasGroup _canvasGroup;

    [Header("Text Displays")]
    [SerializeField] private TMP_Text _valueText;
    [SerializeField] private TMP_Text _weightText;
    [Tooltip("Optional. Shows the bag carried in the hand.")]
    [SerializeField] private TMP_Text _handBagText;

    [Header("Weight Progress Bar")] 
    [SerializeField] private Image _weightFillBar;
    
    [Header("Throw Progress Bar")]
    [SerializeField] private Image _throwFillBar;
    
    [Header("Visual Settings")]
    [SerializeField] private Gradient _weightBarGradient;
    [SerializeField] private float _fadeDuration;
    
    private PlayerDuffleBagController _controller;
    private Tween _fadeTween;
    private bool _isHidden = true;

    private void OnEnable()
    {
        if (LocalPlayerContext.HasLocalPlayer && LocalPlayerContext.Player)
            Bind(LocalPlayerContext.Player.DuffleBagController);
        
        LocalPlayerContext.OnLocalPlayerSpawned += HandlePlayerSpawned;
        LocalPlayerContext.OnLocalPlayerDespawned += HandlePlayerDespawned;
    }

    private void OnDisable()
    {
        LocalPlayerContext.OnLocalPlayerSpawned -= HandlePlayerSpawned;
        LocalPlayerContext.OnLocalPlayerDespawned -= HandlePlayerDespawned;
        Unbind();
        HideIndicatorImmediate();
    }

    private void Update()
    {
        if (!_throwFillBar)
            return;

        _throwFillBar.fillAmount = _controller && _controller.IsChargingThrow
            ? _controller.ThrowChargeNormalized
            : 0f;
    }

    private void HandlePlayerSpawned(PlayerFacade player)
    {
        if (player) 
            Bind(player.DuffleBagController);
    }

    private void HandlePlayerDespawned(PlayerFacade player)
    {
        Unbind();
        HideIndicator();
    }

    private void Bind(PlayerDuffleBagController controller)
    {
        Unbind();
        _controller = controller;
        if (!_controller)
        {
            HideIndicator();
            return;
        }
        
        _controller.OnBagStateChanged += RefreshDisplay;
        _controller.OnWeightChanged += HandleWeightChanged;
        _controller.OnValueChanged += HandleValueChanged;
        RefreshDisplay();
    }

    private void Unbind()
    {
        if (_throwFillBar)
            _throwFillBar.fillAmount = 0f;

        if (!_controller) 
            return;
        
        _controller.OnBagStateChanged -= RefreshDisplay;
        _controller.OnWeightChanged -= HandleWeightChanged;
        _controller.OnValueChanged -= HandleValueChanged;
        _controller = null;
    }

    private void RefreshDisplay()
    {
        if (!_controller || !_controller.HasAnyBag)
        {
            HideIndicator();
            return;
        }

        ShowIndicator();
        HandleWeightChanged(_controller.CurrentWeight, _controller.MaxCapacityKg);
        HandleValueChanged(_controller.CurrentValue);
        RefreshHandBagText();
    }

    // Event-driven (bag pickups, throws), not per frame, so building the string here is fine.
    private void RefreshHandBagText()
    {
        if (!_handBagText) return;

        _handBagText.text = _controller.HasHandBag
            ? $"IN HAND  ${_controller.HandBagValue:N0}  {_controller.HandBagWeight:F1} kg"
            : string.Empty;
    }

    private void HandleWeightChanged(float currentWeight, float maxWeight)
    {
        if (_weightText)
            _weightText.text = $"{currentWeight:F1} / {maxWeight:F1} kg";
        float ratio = maxWeight > 0.01f ? Mathf.Clamp01(currentWeight / maxWeight) : 0f;
        if (_weightFillBar)
        {
            _weightFillBar.fillAmount = ratio;
            if (_weightBarGradient != null)
            {
                _weightFillBar.color = _weightBarGradient.Evaluate(ratio);
            }
        }
    }

    private void HandleValueChanged(int totalValue)
    {
        if (_valueText)
            _valueText.text = $"${totalValue:N0}";
    }

    private void ShowIndicator()
    {
        if (!_bagRootContainer || !_isHidden)
            return;
        
        StopAnimations();
        
        _bagRootContainer.SetActive(true);
        if (_canvasGroup)
        {
            _canvasGroup.blocksRaycasts = true;
            _canvasGroup.interactable = true;
            if (_fadeDuration > 0f)
                _fadeTween = Tween.Alpha(_canvasGroup, 1f, _fadeDuration);
            else
                _canvasGroup.alpha = 1f;
        }
        _isHidden = false;
    }

    private void HideIndicator()
    {
        if (_throwFillBar)
            _throwFillBar.fillAmount = 0f;

        if (!_bagRootContainer || _isHidden)
            return;
        
        StopAnimations();

        if (_canvasGroup && _fadeDuration > 0f && isActiveAndEnabled)
        {
            _fadeTween = Tween.Alpha(_canvasGroup, 0f, _fadeDuration).OnComplete(() =>
            {
                if (_bagRootContainer) _bagRootContainer.SetActive(false);
                if (_canvasGroup)
                {
                    _canvasGroup.blocksRaycasts = false;
                    _canvasGroup.interactable = false;
                }
            });
        }
        else
        {
            _bagRootContainer.SetActive(false);
            if (_canvasGroup)
            {
                _canvasGroup.alpha = 0f;
                _canvasGroup.blocksRaycasts = false;
                _canvasGroup.interactable = false;
            }
        }

        _isHidden = true;
    }

    private void HideIndicatorImmediate()
    {
        StopAnimations();
        if (_throwFillBar)
            _throwFillBar.fillAmount = 0f;
        if (_bagRootContainer)
            _bagRootContainer.SetActive(false);
        if (_canvasGroup)
        {
            _canvasGroup.alpha = 0f;
            _canvasGroup.blocksRaycasts = false;
            _canvasGroup.interactable = false;
        }
        _isHidden = true;
    }

    private void StopAnimations()
    {
        _fadeTween.Stop();
    }
}
}