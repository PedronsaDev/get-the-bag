# HUD Contracts Guide

This document defines the live runtime data contracts between gameplay systems and the HUD.

- **Ownership boundary**: Gameplay owns the providers below; the HUD owns `UIRoot.prefab` layout and visual presentation.
- **Runtime UI stack**: uGUI + TextMeshPro.
- **Read-only rule**: HUD scripts should read state and subscribe to events, never mutate gameplay state directly (except documented user-triggered actions such as host `ReturnToHub()`).
- **UI input blocker rule**: Every fullscreen menu, modal, or dialog that blocks gameplay MUST set `_blocksActions = true` (or `IInputBlocker.BlocksActions => true`) and route UI interaction through Unity EventSystem / `UIInput`.

---

## Quick Reference

| HUD Feature | Provider Type | Discovery | Primary Events | Live Polling Needed? |
| :--- | :--- | :--- | :--- | :--- |
| Health, Armor, Downs, Bleed-Out | `PlayerHealthSystem` | `LocalPlayerContext.Player.Health` | `OnVitalsChanged`, `OnDamaged`, `OnArmorBroken`, `OnLifeStateChanged` | Only while `IsArmorRegenerating \|\| IsDowned` (`GetSnapshot()`) |
| Ammo, Reload, Spread, Mods | `PlayerWeaponController` | `LocalPlayerContext.Player.WeaponController` | `OnAmmoChanged`, `OnEquipmentChanged`, `OnShotAccepted` | `CurrentSpreadDegrees` & reload progress while reloading |
| Duffle Bag & Throw Charge | `PlayerDuffleBagController` | `LocalPlayerContext.Player.DuffleBagController` | `OnBagStateChanged`, `OnWeightChanged`, `OnValueChanged` | `ThrowChargeNormalized` while `IsChargingThrow` |
| Extraction Holdout | `ExtractionZone` | `ExtractionZone.Active` | `OnExtractionActivated`, `OnPlayerExtractionResolved` | `CountdownRemaining.value` / `HoldoutNormalized` while `IsCountdownActive.value` |
| Threat / Assault Banner | `IThreatStatus` | `ThreatStatus.Current` | Poll changes (1 Hz SyncVars) | Check `RaidManager.Instance && RaidLifecycle.AllowsAI` |
| Raid Timer, Haul & Results | `RaidManager` + `RaidEventChannel` | `RaidManager.Instance` & `Resources.Load<RaidEventChannel>` | `OnRaidManagerUpdated`, `OnStateChanged`, `OnResultsReady` | `TimeRemaining.value`, `SecuredBagCount.value`, `SecuredValue.value`, `ReturnCountdown.value` |
| World Interaction Prompts | `PlayerInteractor` | `LocalPlayerContext.Player.Interactor` | `OnPromptStateChanged`, `OnHoldProgressChanged`, `OnInteractionDenied` | Fully event-driven (zero per-frame polling) |
| Enemy Target Health (Opt-In) | `PlayerTargetDetector` | `LocalPlayerContext.Player.TargetDetector` | `OnTargetChanged(IDamageable, bool)` | Event-driven (scanner sleeps until a listener subscribes) |

---

## Local Player Binding Pattern

Always bind player-scoped HUD widgets through `LocalPlayerContext` (see [PlayerHUDBinder.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Core/PlayerHUDBinder.cs)) so scene transitions, respawns, and disconnects cleanly unbind:

```csharp
using Project.Player;
using UnityEngine;

private void OnEnable()
{
    LocalPlayerContext.OnLocalPlayerSpawned += HandleSpawned;
    LocalPlayerContext.OnLocalPlayerDespawned += HandleDespawned;
    if (LocalPlayerContext.HasLocalPlayer)
        HandleSpawned(LocalPlayerContext.Player);
}

private void OnDisable()
{
    LocalPlayerContext.OnLocalPlayerSpawned -= HandleSpawned;
    LocalPlayerContext.OnLocalPlayerDespawned -= HandleDespawned;
    Unbind();
}
```

---

## 1. Player Vitals (`PlayerHealthSystem`)

- **Namespace**: `Project.Player.Health`
- **Access**: `LocalPlayerContext.Player.Health`
- **Reference widget**: [PlayerHealthUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Combat/PlayerHealthUI.cs)

`PlayerHealthSystem` replicates discrete values + timestamps rather than per-frame `SyncVar<float>` updates. Subscribe to `OnVitalsChanged` for instant discrete hits/heals/downs, and call `GetSnapshot()` in `Update()` only while armor is regenerating or the player is downed.

| Member | Type | Notes |
| :--- | :--- | :--- |
| `GetSnapshot()` | `PlayerVitalsSnapshot` | Evaluated at synced network time (interpolates armor regen & bleed-out) |
| `OnVitalsChanged` | `event Action<PlayerVitalsSnapshot>` | Fires on spawn, damage, heal, armor change, down, revive, death |
| `OnDamaged` | `event Action<DamageResult>` | Hit feedback (direction/hit point, critical flag, armor vs health split) |
| `OnArmorBroken` | `event Action` | Audio/flash hook when armor hits 0 |
| `OnLifeStateChanged` | `event Action<PlayerLifeState, PlayerLifeState>` | `(previous, current)`: `Alive`, `Downed`, `Dead` |
| `OnDownedStateChanged` | `event Action<bool>` | Convenience boolean for downed overlay |
| `OnTrueDeath` | `event Action` | Fires when entering custody / permanent death |

**`PlayerVitalsSnapshot` fields**:
- `Health`, `MaxHealth`, `HealthNormalized`
- `Armor`, `MaxArmor`, `ArmorNormalized`
- `DownsRemaining`, `MaxDowns`
- `LifeState` (`Alive`, `Downed`, `Dead`), `IsAlive`, `IsDowned`, `IsDead`
- `IsArmorRegenerating`, `ArmorRegenDelayRemaining`
- `BleedOutRemaining`, `BleedOutDuration`, `BleedOutNormalized`
- `Invulnerable`

**Friendly Fire rule**: Read `MatchRules.FriendlyFireEnabled` (`Project.Match`) if showing a lobby/HUD indicator.

```csharp
private void Update()
{
    if (!_health) return;
    var snap = _health.GetSnapshot();
    if (snap.IsArmorRegenerating || snap.IsDowned)
        RenderVitals(snap);
}
```

---

## 2. Weapon, Ammo, Reload, Spread & Mod Badges (`PlayerWeaponController`)

- **Namespace**: `Project.Player.Combat` (network types in `Project.Combat.Weapons`, definitions in `Project.Definitions.Weapons`)
- **Access**: `LocalPlayerContext.Player.WeaponController`
- **Reference widgets**: [WeaponAmmoUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Combat/WeaponAmmoUI.cs), [CrosshairUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Combat/CrosshairUI.cs)

Ammo updates arrive via lightweight `OnAmmoChanged` (`WeaponAmmoState`) on every shot without re-sending weapon IDs or attachment arrays. Equip/slot/reload changes arrive via `OnEquipmentChanged` (`WeaponEquipmentState`).

| Member | Type | Notes |
| :--- | :--- | :--- |
| `HasActiveWeapon` | `bool` | True when an active weapon ID is equipped |
| `ActiveMagazineAmmo` / `ActiveReserveAmmo` | `int` | Resolved active-slot counts |
| `ActiveAmmo` | `WeaponAmmoState` | `{ Slot, MagazineAmmo, ReserveAmmo }` |
| `ConfirmedState` | `WeaponEquipmentState` | `{ Main, Secondary, ActiveSlot, Action, ReloadType, ActionStartedAt, ActionDuration, EquipRevision }` |
| `NetworkTime` | `double` | Synced PurrNet clock for reload bar interpolation |
| `CurrentSpreadDegrees` | `float` | Live hipfire/ADS spread cone angle (includes fire bloom, sprint, airborne penalties) |
| `ActiveResolvedStats` | `WeaponResolvedStats` | Mod-resolved stats (`IsSuppressed`, `MagazineSize`, `NoiseRadius`, `FireRate`, etc.) |
| `OnAmmoChanged` | `event Action<WeaponAmmoState>` | Fires per shot / reload completion |
| `OnEquipmentChanged` | `event Action<WeaponEquipmentState>` | Fires on equip, slot swap, reload start/end |
| `OnShotAccepted` | `event Action<WeaponShot>` | Fired when the server accepts a shot |

**Reload progress bar snippet**:
```csharp
var state = _weapon.ConfirmedState;
bool reloading = state.Action == WeaponActionState.Reloading && state.ActionDuration > 0.001f;
float reloadProgress = reloading
    ? Mathf.Clamp01((float)((_weapon.NetworkTime - state.ActionStartedAt) / state.ActionDuration))
    : 0f;
```

**Dynamic crosshair spread & ADS fade**:
- Map `_weapon.CurrentSpreadDegrees` to crosshair reticle pixel gap (e.g., `baseGap + spreadDegrees * pixelsPerDegree`).
- Subscribe to `PlayerWeaponEventChannel.OnADSStarted` / `OnADSEnded` to fade out hipfire crosshair during ADS (see `CrosshairUI`).

**Weapon mod badges snippet**:
```csharp
using Project.Content;

var active = _weapon.ConfirmedState.ActiveWeapon;
var registry = GameContent.WeaponAttachments;
if (registry && active.AttachmentIds != null)
{
    for (int i = 0; i < active.AttachmentIds.Length; i++)
    {
        if (registry.TryGetById(active.AttachmentIds[i], out var mod))
        {
            // Render badge using mod.DisplayName, mod.Slot, mod.IsSuppressed
        }
    }
}
```

---

## 3. Duffle Bag & Throw Charge (`PlayerDuffleBagController`)

- **Namespace**: `Project.Player.Loot`
- **Access**: `LocalPlayerContext.Player.DuffleBagController`
- **Reference widget**: [DuffleBagUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Loot/DuffleBagUI.cs)

| Member | Type | Notes |
| :--- | :--- | :--- |
| `HasBag` / `HasHandBag` / `HasAnyBag` | `bool` | Back bag vs. off-hand bag state |
| `CurrentWeight` / `MaxCapacityKg` / `EncumbranceRatio` | `float` | Back bag fill (0..1) |
| `CurrentValue` | `int` | Back bag dollar value |
| `HandBagWeight` / `HandBagValue` / `HandBagEncumbranceRatio` | `float` / `int` | Off-hand bag telemetry |
| `CarriedValue` | `int` | Combined back + hand bag value |
| `IsChargingThrow` / `ThrowChargeNormalized` | `bool` / `float` | Live 0..1 hold-to-throw meter |
| `OnBagStateChanged` | `event Action` | Fired on pickup, drop, throw, or clear |
| `OnWeightChanged` | `event Action<float, float>` | `(currentWeight, maxCapacityKg)` |
| `OnValueChanged` | `event Action<int>` | Back bag value updated |

> **Gameplay rule note**: Carrying a hand bag permits hipfired pistols only. Switching to a primary weapon, aiming down sights, reloading, vaulting, or firing a non-pistol automatically drops the hand bag (triggering `OnBagStateChanged`).

---

## 4. Extraction Holdout (`ExtractionZone`)

- **Namespace**: `Project.Match.Zones`
- **Access**: `ExtractionZone.Active` (null outside raid scenes that have an extraction zone)

| Member | Type | Notes |
| :--- | :--- | :--- |
| `IsActivated` | `SyncVar<bool>` | True once a player starts extraction |
| `IsCountdownActive` | `SyncVar<bool>` | True while the holdout countdown is ticking |
| `CountdownRemaining` | `SyncVar<float>` | Seconds remaining (throttled `SyncVar`) |
| `CountdownDuration` | `float` | Total configured holdout duration in seconds |
| `HoldoutNormalized` | `float` | Convenience `0..1` progress (`1 - remaining / duration`) |
| `OnExtractionActivated` | `event Action` | Local/server hook when extraction starts |
| `OnPlayerExtractionResolved` | `event Action<PlayerID, bool>` | Per-player `(id, extracted)` notification on completion |

```csharp
var zone = ExtractionZone.Active;
bool showCountdown = zone && zone.IsCountdownActive.value;
if (showCountdown)
{
    float remaining = Mathf.Max(0f, zone.CountdownRemaining.value);
    float progress = zone.HoldoutNormalized;
}
```

---

## 5. Threat & Police Assault State (`IThreatStatus`)

- **Namespace**: `Project.Core.Raid`
- **Access**: `ThreatStatus.Current` (implemented by `RaidThreatDirector` on `[CORE_SERVICES]`)
- **Reference widget**: [ThreatHudUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Match/ThreatHudUI.cs)

`RaidThreatDirector` lives in persistent core services, so gate visibility with `RaidManager.Instance && RaidLifecycle.AllowsAI`.

| Member | Type | Notes |
| :--- | :--- | :--- |
| `Phase` | `ThreatPhase` | `Stealth`, `Alarmed`, `Assault`, `Break`, `FinalPush` |
| `SecondsInPhase` | `float` | Whole seconds remaining in timed phases (`0` when untimed) |
| `AssaultNumber` | `int` | 1-based assault wave index |
| `AlarmReason` | `byte` | `0=GuardAlerted`, `1=BodyFound`, `2=CivilianCall`, `3=CivilianKilled`, `4=CivilianEscaped`, `255=NoAlarmReason` |
| `CivilianKills` | `int` | Total civilians killed in the current raid |
| `EnemiesAlive` | `int` | Living Guard + Police agents |

---

## 6. Raid Timer, Secured Haul & Post-Raid Results (`RaidManager` & `RaidEventChannel`)

- **Namespace**: `Project.Match`
- **Access**: `RaidManager.Instance` and `Resources.Load<RaidEventChannel>(RaidEventChannel.ResourcePath)`
- **Reference widgets**: [RaidUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Match/RaidUI.cs), [SecuredHaulUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Match/SecuredHaulUI.cs), [RaidResultsUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Match/RaidResultsUI.cs)

**`RaidEventChannel` events**:
- `OnRaidManagerUpdated(RaidManager)` — fires when a raid starts or changes scene.
- `OnStateChanged(RaidState)` — `Preparing`, `InRaid`, `ExtractionHoldout`, `Completed`, `Failed`.
- `OnResultsReady(RaidResults)` — fires once per resolved run after local scrip has been deposited.

**`RaidManager` state & host action**:
- `CurrentState` (`SyncVar<RaidState>`), `IsRaidActive`, `IsResolved`
- `TimeRemaining` (`SyncVar<float>`)
- `StandingPlayerCount`, `DownedPlayerCount`, `DeadPlayerCount` (`SyncVar<int>`)
- `SecuredBagCount`, `SecuredValue` (`SyncVar<int>`)
- `Results` (`SyncVar<RaidResults>`), `ReturnCountdown` (`SyncVar<float>`)
- `ReturnToHub()` — host-only action (safely ignored on non-host clients). `RaidResultsUI.RequestReturnToHub()` exposes this as a zero-arg UnityEvent button hook.

**Local player results lookup**:
Always resolve the local player entry via `results.TryGetLocalPlayer(out RaidPlayerResult me)` so both online multiplayer (`NetworkManager.main.localPlayer`) and offline/solo testing (`PlayerID.Server`) work consistently.

**Results input blocking**:
`RaidResultsUI` implements `IInputBlocker` (`_blockInputWhileVisible = true`) and registers/unregisters with `UIBlockerSystem` automatically so gameplay actions are blocked and the cursor is unlocked for any host return button.

---

## 7. Opt-In Target Health Indicator (`PlayerTargetDetector`)

- **Namespace**: `Project.Player.Detection`
- **Access**: `LocalPlayerContext.Player.TargetDetector`
- **Reference widget**: [TargetHealthIndicatorUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Combat/TargetHealthIndicatorUI.cs)

To avoid wasted per-frame 80 m physics scans when enemy health bars are unused:
- `PlayerTargetDetector` **skips scanning** whenever `OnTargetChanged == null && !_alwaysScan`.
- `TargetHealthIndicatorUI` ships with `_enableTargetDetection = false` while its bar fill methods are stubs.
- If enemy health bars are added to the HUD later, wire the bar visuals in `TargetHealthIndicatorUI` (or subscribe your own widget to `player.TargetDetector.OnTargetChanged`) and enable `_enableTargetDetection` — scanning activates automatically on subscription.

---

## 8. World Interaction Prompts (`PlayerInteractor`)

- **Namespace**: `Project.Player.Interaction` (snapshot types in `Project.Core.Interaction`)
- **Access**: `LocalPlayerContext.Player.Interactor`
- **Reference widget**: [InteractionPromptUI.cs](file:///c:/Projects/unity-projects/get-the-bag/Assets/_Project/Scripts/Runtime/Presentation/UI/Interaction/InteractionPromptUI.cs)

`PlayerInteractor` publishes an immutable `InteractionPromptSnapshot` **only when content changes** (new target, option enable/reason change, subtext change, or keybind/device change). HUD widgets do not need per-frame `Update()` polling.

| Member | Type | Notes |
| :--- | :--- | :--- |
| `CurrentPrompt` | `InteractionPromptSnapshot` | Latest prompt snapshot (`HasTarget`, `TargetName`, `Subtext`, `AccentColor`, `KeyDisplayName`, `Options`, `ActiveHoldOptionId`, `HoldProgress`) |
| `CurrentHoldProgress` | `float` | Active hold ratio (`0..1`) |
| `InteractKeyDisplayName` | `string` | Live Input System display label (`"F"` or active gamepad button — never hardcode `"[F]"`) |
| `OnPromptStateChanged` | `event Action<InteractionPromptSnapshot>` | Primary render event (fires when target, options, subtext, or key label change) |
| `OnHoldStarted` | `event Action<IInteractable, InteractionOption>` | Audio/animation hook when a hold begins |
| `OnHoldProgressChanged` | `event Action<float>` | Smooth `0..1` bar updates during holds |
| `OnHoldCancelled` | `event Action<IInteractable, InteractionOption>` | Fired when a hold is released early, interrupted by damage, or walked out of range |
| `OnInteractionExecuted` | `event Action<IInteractable, InteractionOption>` | Fired when an option completes |
| `OnInteractionDenied` | `event Action<IInteractable, InteractionOption, string>` | Shake/audio error feedback hook with `(target, option, reason)` |

**`InteractionOptionSnapshot` & Dedicated Key Sprite Icons (`InputGlyphLibrary`)**:
- `GameContent.InputGlyphs` (`InputGlyphLibrary`, auto-populated from Kenney Input Sprites via `Tools -> Input -> Rebuild Input Glyph Library`) maps any Unity Input System control path + device family (`KeyboardMouse`, `Xbox`, `PlayStation`) to filled and outline `Sprite`s.
- **Dedicated `Image` icon wiring (Option 2)**:
  - On `InteractionPromptUI`, assign `_pressKeyIcon` / `_holdKeyIcon` (or assign `_actionRowsContainer` + `_dynamicRowPrefab` using `InteractionPromptRowUI` with `Image _keyIcon`, `TMP_Text _labelText`, and radial `Image _holdFillRing`).
  - When a key `Image` is assigned and `GameContent.InputGlyphs.TryGetSprite(snapshot.InputPrompt, out Sprite sprite, preferOutline)` succeeds, the prompt automatically displays the `Sprite` and renders clean verb text (`option.FormatVerbOnly()` — e.g. `"Stow Gold Bar"`, `"Hold Revive"`) without `"[F]"`.
  - If no `Image` is assigned (existing `UIRoot.prefab`) or a rebound key has no sprite, it falls back gracefully to `option.FormatPrompt(snapshot.KeyDisplayName)` (`"[F] Stow Gold Bar"` / `"[Hold F] Revive"`).
  - For any other HUD key icon (e.g. Drop Bag `[G]`, Reload `[R]`), drop `InputGlyphIconUI` (`Project.UI.Core`) onto a UI `Image` and set `_actionName` (`"DropBag"`, `"Reload"`, `"Interact"`).


