using Project.Core.Input;
using Project.Core.Player;
using Project.Player.Combat;
using Project.Player.Detection;
using Project.Player.Health;
using Project.Player.Input;
using Project.Player.Interaction;
using Project.Player.Locomotion;
using Project.Player.Loot;
using Project.Player.Profile;
using PurrNet;
using UnityEngine;

namespace Project.Player
{
[DefaultExecutionOrder(-100)]
public class PlayerFacade : NetworkBehaviour
{
    [Header("References")]
    [SerializeField] private LocalPlayerInputProvider _inputProvider;
    [SerializeField] private LocomotionController _locomotionController;
    [SerializeField] private PlayerInteractor _interactor;
    [SerializeField] private PlayerTargetDetector _targetDetector;
    [SerializeField] private PlayerHealthSystem _health;
    [SerializeField] private PlayerProfile _profile;
    [SerializeField] private PlayerDuffleBagController _duffleBagController;
    [SerializeField] private PlayerWeaponController _weaponController;
    [SerializeField] private int _remotePlayerLayerIndex;

    public LocomotionController LocomotionController => _locomotionController;
    public PlayerHealthSystem Health => _health;
    public IPlayerInputProvider InputProvider => _activeInputProvider;
    public LocalPlayerInputProvider LocalInputProvider => _inputProvider;
    public PlayerInteractor Interactor => _interactor;
    public PlayerTargetDetector TargetDetector => _targetDetector;
    public PlayerProfile Profile => _profile;
    public PlayerDuffleBagController DuffleBagController => _duffleBagController;
    public PlayerWeaponController WeaponController => _weaponController;
    public LocomotionState LocomotionState => _locomotionController ? _locomotionController.State : default;
    public PlayerInputData CurrentInput { get; private set; }

    private IPlayerInputProvider _activeInputProvider;

    // Console commands use the same lookup and then read this facade's cached components.
    public static PlayerFacade Find(int playerId = -1)
    {
        if (playerId < 0)
        {
            if (LocalPlayerContext.Player) return LocalPlayerContext.Player;
            return FindAnyObjectByType<PlayerFacade>();
        }

        foreach (var identifier in PlayerIdentifier.ActivePlayers)
        {
            if (!identifier || !identifier.PlayerID.HasValue || identifier.PlayerID.Value.id.value != (ulong)playerId)
                continue;

            var player = identifier.GetComponent<PlayerFacade>();
            if (!player) player = identifier.GetComponentInParent<PlayerFacade>();
            if (!player) player = identifier.transform.root.GetComponentInChildren<PlayerFacade>(true);
            if (player) return player;
        }
        return null;
    }

    private void Awake()
    {
        if (!_inputProvider)
            _inputProvider = GetComponent<LocalPlayerInputProvider>() ?? GetComponentInChildren<LocalPlayerInputProvider>();

        _activeInputProvider = (IPlayerInputProvider)_inputProvider ?? GetComponent<IPlayerInputProvider>() ?? GetComponentInChildren<IPlayerInputProvider>();

        if (!_locomotionController)
            _locomotionController = GetComponent<LocomotionController>() ?? GetComponentInChildren<LocomotionController>();
        if (!_health)
            _health = GetComponent<PlayerHealthSystem>() ?? GetComponentInChildren<PlayerHealthSystem>(true) ?? GetComponentInParent<PlayerHealthSystem>(true);
        if (!_interactor)
            _interactor = GetComponent<PlayerInteractor>() ?? GetComponentInChildren<PlayerInteractor>();
        if (!_targetDetector)
            _targetDetector = GetComponent<PlayerTargetDetector>() ?? GetComponentInChildren<PlayerTargetDetector>();
        if (!_profile)
            _profile = GetComponent<PlayerProfile>() ?? GetComponentInChildren<PlayerProfile>();
        if (!_duffleBagController)
            _duffleBagController = GetComponent<PlayerDuffleBagController>();
        if (!_weaponController)
            _weaponController = GetComponent<PlayerWeaponController>() ?? GetComponentInChildren<PlayerWeaponController>();
    }

    protected override void OnSpawned()
    {
        enabled = isOwner;

        if (!isOwner)
        {
            ApplyRemotePlayerLayers();
            return;
        }

        LocalPlayerContext.RegisterLocalPlayer(this);
    }

    protected override void OnDespawned()
    {
        if (!isOwner)
            return;

        LocalPlayerContext.UnregisterLocalPlayer(this);
    }

    private void Update()
    {
        if (!isOwner)
            return;

        CurrentInput = _activeInputProvider?.GetCurrentInput() ?? PlayerInputData.Empty;
    }

    // Moves the root AND the Character body collider (plus any PlayerSelf child colliders) to PlayerOthers
    // so remote players are hit by weapon hitscans when friendly fire is enabled, without touching Interactable/Viewmodel layers.
    private void ApplyRemotePlayerLayers()
    {
        int selfLayer = LayerMask.NameToLayer("PlayerSelf");
        gameObject.layer = _remotePlayerLayerIndex;

        if (_locomotionController)
            _locomotionController.gameObject.layer = _remotePlayerLayerIndex;

        if (selfLayer < 0)
            return;

        var colliders = GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] && colliders[i].gameObject.layer == selfLayer)
                colliders[i].gameObject.layer = _remotePlayerLayerIndex;
        }
    }
}
}
