using Project.Core;
using Project.Player.Profile;
using PurrNet;
using TMPro;
using UnityEngine;

namespace Project.UI.Player
{
public class PlayerOverheadUI : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerProfile _playerProfile;
    [SerializeField] private Canvas _worldCanvas;
    [SerializeField] private TMP_Text _nameText;

    private void Awake()
    {
        if (!_playerProfile)
            _playerProfile = GetComponentInParent<PlayerProfile>();
    }

    protected override void OnSpawned()
    {
        base.OnSpawned();

        if (isOwner)
        {
            gameObject.SetActive(false);
            return;
        }

        gameObject.SetActive(true);

        if (_worldCanvas && CameraRig.Instance && CameraRig.Instance.Camera)
            _worldCanvas.worldCamera = CameraRig.Instance.Camera;

        if (!_playerProfile)
            _playerProfile = GetComponentInParent<PlayerProfile>();

        if (!_playerProfile)
            return;

        _playerProfile.OnDisplayNameChanged += HandlePlayerNameChanged;
        HandlePlayerNameChanged(_playerProfile.DisplayName);
    }

    protected override void OnDespawned()
    {
        if (_playerProfile)
            _playerProfile.OnDisplayNameChanged -= HandlePlayerNameChanged;

        base.OnDespawned();
    }

    protected override void OnDestroy()
    {
        if (_playerProfile)
            _playerProfile.OnDisplayNameChanged -= HandlePlayerNameChanged;

        base.OnDestroy();
    }

    public void HandlePlayerNameChanged(string newName)
    {
        if (_nameText)
            _nameText.text = newName;
    }
}
}
