# PurrNet 1.24.1 Project Knowledge Base

Project networking reference for **PurrNet 1.24.1** (`Packages/manifest.json` release ref). Always confirm exact signatures against the installed package source in `Library/PackageCache/dev.purrnet.purrnet@*` and the [official PurrNet docs](https://purrnet.dev/docs).

## Core API Rules (Verified on PurrNet 1.24.1)

- **Attribute syntax**: Use C# named constructor arguments with `:` (never `=`):
  - `[ServerRpc(requireOwnership: false)]`, `[ObserversRpc(runLocally: false)]`
- **Caller identity**: Append `RPCInfo info = default` to `[ServerRpc]` methods; PurrNet's IL weaver injects `info.sender`. Never accept a client-supplied `PlayerID` as proof of identity.
- **Player collection**: `NetworkManager.main.playerModule.players` (`IReadOnlyList<PlayerID>`), `NetworkManager.main.localPlayer` (`PlayerID`), `NetworkManager.main.playerModule.localPlayerId` (`PlayerID?`).
- **Offline / solo identity**: `PlayerIdentifier.PlayerID` returns `owner.Value` online and `PlayerID.Server` when offline. Use `RaidResults.TryGetLocalPlayer(out var me)` for post-raid lookup so online and offline match cleanly.
- **Stop & kick**:
  - Stop local peer: `if (net.isServer) net.StopServer(); if (net.isClient) net.StopClient();`
  - Kick remote player (`NetworkCommands.KickPlayer`): `net.playerModule.TryGetConnection(targetId, out Connection conn)` → `net.rawTransport.CloseConnection(conn);`
- **Spawning prefabs**: Always `Instantiate(_prefab, pos, rot)` → `NetworkManager.main.Spawn(instance.gameObject)` → configure `instance`. Never mutate or query physics on `_prefab`.
- **Extensibility**: Never edit PurrNet package source. Customize spawning via `IProvideSpawnPoints` (`ValidatedSpawnPointProvider`) and `IProvidePrefabInstantiated`.
- **Shared clock**: `networkManager.tickModule.syncedPreciseTick * networkManager.tickModule.tickDeltaDouble` gives server-aligned unscaled seconds for reload timing, armor regen, and bleed-out timestamps.

---

## Authority & Replication Matrix

Prefer built-in PurrNet components (`NetworkTransform`, `NetworkAnimator`, `SyncVar`, RPCs) over custom transport streams.

| System | Owner / Authority | Replication Mechanism | Bandwidth & Safety Notes |
| :--- | :--- | :--- | :--- |
| **Player Movement & Stance** | Owner (`LocomotionController`, KCC) | `NetworkTransform` + `NetworkAnimator` (`ownerAuth: true`) + `SyncVar<PlayerStance>` (`ownerAuth: true`) | Server validates shot/throw origins against `PlayerStanceOrigin.GetEyeOffset(CurrentStance)` |
| **Player Vitals (`PlayerHealthSystem`)** | Server | Discrete `SyncVar`s (`Health`, `AnchorArmor`, `ArmorRegenResumeTime`, `DownsRemaining`, `LifeState`, `BleedOutEndTime`, `Invulnerable`) + feedback `ObserversRpc`s | **Zero per-frame SyncVar writes** — clients interpolate armor regen & bleed-out locally from synced timestamps |
| **Friendly Fire (`MatchRules`)** | Server | `SyncVar<bool> FriendlyFireEnabled` | Checked inside `PlayerVitalsModel.IsFriendlyFireBlocked`; never blocks AI or self-damage |
| **Weapons (`PlayerWeaponController`)** | Server | Split `SyncVar<WeaponEquipmentState>` (loadout/slot/reload timing) + lightweight `SyncVar<WeaponAmmoState>` (active slot mag/reserve) + shot `ObserversRpc` | Firing never clones or re-serializes `AttachmentIds` |
| **Duffle Bag (`PlayerDuffleBagController`)** | Server | `SyncVar`s (`HasBag`, `CurrentWeight`, `CurrentValue`, `HasHandBag`, `HandBagWeight`, `HandBagValue`) | Server enforces standing check + max reach distance on pickup/stow; drops all bags on owner disconnect during live raid |
| **Match & Extraction (`RaidManager`, `ExtractionZone`)** | Server | `SyncVar`s (`CurrentState`, `TimeRemaining` throttled, `SecuredBagCount`, `SecuredValue`, `Results`, `ReturnCountdown`, `IsCountdownActive`, `CountdownRemaining`) | `LevelReadyGate` auto-picks up local host-client even on direct Editor Play in `Scene_Bank` |
| **AI Threat & Waves (`RaidThreatDirector`)** | Server (`[CORE_SERVICES]`) | `SyncVar`s (`ThreatPhase`, `SecondsInPhase`, `AssaultNumber`, `AlarmReason`, `CivilianKills`, `EnemiesAlive`) | Exposed cross-assembly through `ThreatStatus.Current` (`IThreatStatus`); dormant in non-raid scenes |
| **AI Agents (`AIBrain` + lean prefab)** | Server | **4 networked components per enemy**: `AIBrain`, `HealthComponent`, `NetworkTransform`, `NetworkAnimator` | Subsystems (`AINavMeshLocomotion`, `AIVisionSensor`, `AITargetMemory`, `AIAimLookController`, `AIWeaponExecutor`) are plain `MonoBehaviour`s; fire tracers/muzzle/SFX broadcast via `AIBrain.RpcPlayFireFeedback` |

---

## Lifecycle & Scene Coordination

1. **Initialization vs. Spawned Lifetime**: Resolve local component references in `Awake()`. Register manager/network subscriptions in `OnSpawned()` and remove them in `OnDespawned()` (plus defensive cleanup in `OnDestroy()`).
2. **Scene Transitions**: `NetworkSceneCoordinator` owns synchronized scene changes via PurrNet's `sceneModule`. `LevelReadyGate` holds `RaidPhase.Loading` until expected players are spawned and ready, then transitions `RaidLifecycle` to `Live`.
3. **Host + Steam Flow**: `ConnectionStarter` waits for `GameBootstrap` readiness before connecting. `SteamSession` manages host lobby creation, invite joining, and clean teardown without leaking stale callbacks across restarts.
4. **Domain-Reload Safety**: Every static singleton/event (`LocalPlayerContext`, `PlayerIdentifier`, `RaidManager`, `ExtractionZone`, `ThreatStatus`, `RaidLifecycle`, `UIBlockerSystem`, `UIInput`, `MatchRules`, `CoverRegistry`, `AIPerceptionBus`, `AIEscapePoint`) resets on `RuntimeInitializeLoadType.SubsystemRegistration`.
