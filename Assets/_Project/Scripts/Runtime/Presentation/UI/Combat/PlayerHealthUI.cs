using Project.Player.Health;
using TMPro;
using UnityEngine;

namespace Project.UI.Combat
{
public class PlayerHealthUI : MonoBehaviour
{
    [SerializeField] private TMP_Text _healthText;
    [SerializeField] private TMP_Text _shieldText;

    private PlayerHealthSystem _health;
    private bool _subscribed;
    private int _lastDisplayedHealth = -1;
    private int _lastDisplayedArmor = -1;
    private PlayerLifeState _lastLifeState = (PlayerLifeState)255;

    public void Bind(PlayerHealthSystem health)
    {
        if (ReferenceEquals(_health, health)) return;
        Unbind();
        _health = health;
        if (isActiveAndEnabled) Subscribe();
    }

    public void Unbind()
    {
        Unsubscribe();
        _health = null;
        Clear();
    }

    private void OnEnable() => Subscribe();

    private void OnDisable()
    {
        Unsubscribe();
        Clear();
    }

    private void Update()
    {
        if (!_health) return;

        // Smoothly update live interpolated armor regen or bleed-out timer locally without per-frame SyncVars.
        var snapshot = _health.GetSnapshot();
        if (snapshot.IsArmorRegenerating || snapshot.IsDowned)
            RenderVitals(snapshot);
    }

    private void Subscribe()
    {
        if (!_health)
        {
            Clear();
            return;
        }

        if (!_subscribed)
        {
            _health.OnVitalsChanged += RenderVitals;
            _subscribed = true;
        }

        RenderVitals(_health.GetSnapshot());
    }

    private void Unsubscribe()
    {
        if (_subscribed && !ReferenceEquals(_health, null))
            _health.OnVitalsChanged -= RenderVitals;

        _subscribed = false;
    }

    private void RenderVitals(PlayerVitalsSnapshot vitals)
    {
        int hp = Mathf.CeilToInt(vitals.Health);
        int armor = Mathf.CeilToInt(vitals.Armor);

        if (_healthText && (hp != _lastDisplayedHealth || vitals.LifeState != _lastLifeState))
        {
            _lastDisplayedHealth = hp;
            if (vitals.IsDowned)
                _healthText.SetText("DOWN ({0:0}s)", Mathf.Ceil(vitals.BleedOutRemaining));
            else if (vitals.IsDead)
                _healthText.text = "DEAD";
            else
                _healthText.SetText("{0:0} / {1:0}", (float)hp, Mathf.Ceil(vitals.MaxHealth));
        }

        if (_shieldText && (armor != _lastDisplayedArmor || vitals.LifeState != _lastLifeState))
        {
            _lastDisplayedArmor = armor;
            if (vitals.MaxArmor > 0f && vitals.IsAlive)
                _shieldText.SetText("{0:0} / {1:0}", (float)armor, Mathf.Ceil(vitals.MaxArmor));
            else
                _shieldText.text = string.Empty;
        }

        _lastLifeState = vitals.LifeState;
    }

    private void Clear()
    {
        _lastDisplayedHealth = -1;
        _lastDisplayedArmor = -1;
        _lastLifeState = (PlayerLifeState)255;
        if (_healthText) _healthText.text = string.Empty;
        if (_shieldText) _shieldText.text = string.Empty;
    }
}
}
