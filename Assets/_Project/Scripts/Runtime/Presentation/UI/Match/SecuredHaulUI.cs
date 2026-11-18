using Project.Match;
using TMPro;
using UnityEngine;

namespace Project.UI.Match
{
public class SecuredHaulUI : MonoBehaviour
{
    [SerializeField] private CanvasGroup _group;
    [SerializeField] private TMP_Text _label;

    private int _shownBags = -1;
    private int _shownValue = -1;
    private bool _visible = true;

    private void Awake()
    {
        if (!_group && !TryGetComponent(out _group))
            _group = gameObject.AddComponent<CanvasGroup>();

        _group.blocksRaycasts = false;
        _group.interactable = false;
        SetVisible(false);
    }

    private void Update()
    {
        var raid = RaidManager.Instance;
        if (!raid || !raid.IsRaidActive || raid.SecuredBagCount.value == 0)
        {
            SetVisible(false);
            return;
        }

        int bags = raid.SecuredBagCount.value;
        int value = raid.SecuredValue.value;
        if (bags != _shownBags || value != _shownValue)
        {
            _shownBags = bags;
            _shownValue = value;
            if (_label) _label.text = $"SECURED  {bags} {(bags == 1 ? "bag" : "bags")}  ${value:N0}";
        }

        SetVisible(true);
    }

    private void SetVisible(bool visible)
    {
        if (_visible == visible) return;

        _visible = visible;
        _group.alpha = visible ? 1f : 0f;
    }
}
}
