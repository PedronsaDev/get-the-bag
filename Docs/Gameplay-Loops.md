# Gameplay Loops & Core Systems

This document describes the active gameplay rules implemented across `Project.Player`, `Project.Combat`, `Project.Loot`, and `Project.Match`.

---

## 1. Session & Match Loop

```text
Scene_Bootstrap ──► Scene_Intro ──► Scene_Hub (Hideout) ──► Scene_Bank (Heist) ──► RaidResultsUI ──► Scene_Hub
                                        ▲                                                                 │
                                        └──────────────────────── ReturnToHub / Auto-Return ──────────────┘
```

1. **Bootstrap (`Scene_Bootstrap`)**: `GameBootstrap` loads `ContentCatalog`, spawns `[CORE_SERVICES]` and `UIRoot`, loads the player save profile (`DataPersistenceManager`), and routes to `Scene_Intro`.
2. **Intro (`Scene_Intro`)**: `IntroScreenController` presents the title/entry screen and connects the solo host session before loading `Scene_Hub`.
3. **Hideout (`Scene_Hub`)**: Solo hideout where Steam friends can join directly. The host selects a heist via `LevelLaunchController` to transition the crew via `NetworkSceneCoordinator`.
4. **Heist (`Scene_Bank`)**:
   - `LevelReadyGate` transitions `RaidLifecycle` from `Loading` → `Live`, starting `RaidManager` (`InRaid`), spawning loot (`LootSpawnDirector`), and granting starting bags.
   - Players loot valuables into duffle bags, secure bags or carry them, and activate `ExtractionZone` (`ExtractionHoldout`).
   - Holdout completion resolves `RaidOutcome` (`Extracted`, `NobodyExtracted`, `Wiped`, `TimedOut`), computes crew payout + stealth bonus (`+20%`) − civilian kill penalties (`-$500`/kill), deposits each extracted peer's share locally (`RaidPayoutDeposit`), and shows `RaidResultsUI`.
   - After `ReturnCountdown` (or host calling `ReturnToHub()`), the crew returns to `Scene_Hub`.

---

## 2. Movement, Slide & Vault

Owned by `LocomotionController` (KCC motor) + pure helpers `LocomotionSlideSolver`, `VaultDetector`, and `VaultMotion`:

- **Stances (`PlayerStance`)**: `Standing` (eye `1.75 m`), `Crouching` (eye `1.10 m`), `Sliding` (eye `0.80 m`), `Downed` (eye `0.50 m`). Replicated via owner-authoritative `SyncVar<PlayerStance>` so server ballistics and throw origins match the player's actual stance.
- **Removed mechanics**: Double jump, wall jump, and dragging downed teammates have been removed to keep heisting grounded.
- **Sliding (`LocomotionSlideSolver`)**: Requires sprinting forward above minimum speed and off cooldown; accelerates downhill, decays smoothly on flat/uphill slopes, allows gentle steering, and supports slide-jump cancel with capped planar boost.
- **Vaulting & Hurdling (`VaultDetector` + `VaultMotion`)**: Evaluates forward wall alignment, clearance, and landing surface. Uses a smooth quadratic Bezier arc (`VaultMotion`), distinguishing fast low hurdles (preserving forward momentum) from taller ledge climbs. Heavy back bags (`> _heavyBackBagRatio`) block sprinting and vaulting.

---

## 3. Duffle Bag Loop & Strict Hand-Bag Auto-Drop Rule

Owned by `PlayerDuffleBagController`, `LootInteractable`, `WorldDuffleBag`, and `PlayerInteractor`:

- **Two carry slots**:
  - **Back bag**: Stow valuables up to `MaxCapacityKg` (scales movement penalty by `EncumbranceRatio`).
  - **Off-hand bag**: Pick up a second world bag into the off-hand (`_handBagSpeedMultiplier` carry penalty).
- **Strict Hand-Bag Auto-Drop Rule**:
  - While carrying a hand bag, **only hipfired pistols** (`PlayerWeaponController.AllowsWeaponWithHandBag`) are permitted.
  - Switching to a primary weapon, aiming down sights (ADS), reloading, vaulting, or firing a non-pistol **automatically drops the hand bag** at the player's feet.
- **Drop & Throw**: Tapping drop drops at feet; holding charges `ThrowChargeNormalized` (0..1) and launches a `WorldDuffleBag` scaled by bag weight and charge from the stance-correct throw origin with wall-obstruction checks.
- **Server validation**: `LootInteractable`, `WorldDuffleBag`, `ExtractionActivatorInteractable`, and `NetworkedToggle` inherit `NetworkedInteractableBehaviour` and validate standing life state and reach distance on the server via `TryValidateServerSender`. `PlayerInteractor` uses priority-scored targeting (`InteractionScanner`), pure press/hold resolution (`InteractionInputResolver`) with per-action `InteractionHoldPolicy` (`AllowLookAround`, `CancelOnDamage`), and dynamic key formatting (no hardcoded `"[F]"`). Disconnecting mid-raid drops all carried bags on the server.

---

## 4. Payday-Style Player Health, Armor, Downs & Friendly Fire

Owned by `PlayerHealthSystem` (server-authoritative `NetworkBehaviour`), pure logic in `PlayerVitalsModel`, and toggle in `MatchRules`:

- **Armor & Armor-Gate**: Non-piercing hits damage armor first. When `EnableArmorGate` is true, breaking remaining armor absorbs overflow damage instead of chipping health (classic Payday feel).
- **Timestamp Armor Regeneration**: Taking any hit resets `ArmorRegenResumeTime = now + ArmorRegenDelay`. Once reached, armor regenerates smoothly (or snaps full if `InstantFullArmorRegen` is enabled) with zero per-frame `SyncVar` traffic.
- **Downs, Bleed-Out & Custody**:
  - Reaching 0 health while `DownsRemaining > 0` (and another teammate is still standing) transitions to `PlayerLifeState.Downed`, decrements `DownsRemaining`, sets `BleedOutEndTime`, and activates `PlayerDownedInteractable` for teammate revives.
  - Reviving restores `_reviveHealthFraction` health (and optionally full armor).
  - Bleeding out, hitting 0 health with `0` downs remaining, or downing the last standing teammate transitions to `PlayerLifeState.Dead` (custody). If all players are down/dead, `RaidManager` resolves `RaidOutcome.Wiped`.
- **Friendly Fire**: Controlled by `MatchRules.FriendlyFireEnabled` (server `SyncVar<bool>`, console command `hp_friendly_fire`). Off by default; never blocks AI or self-damage.

---

## 5. Payday-Style Gunplay & Weapon Mods v2

Owned by `PlayerWeaponController`, `RuntimeWeapon`, `HitscanUtility`, `WeaponSpreadSolver`, `CameraRecoilSolver`, and `WeaponStatResolver`:

- **Ballistics (`HitscanUtility`)**: Shared non-allocating raycast + pitch-independent orthonormal cone spread (`ApplyConeSpread`) used by both players and AI. Straight flight from muzzle/camera without mid-air curving; respects `Hitbox` location multipliers (`Head = 2.0x`, `Core = 1.0x`, `Limb = 0.75x` on AI prefabs).
- **Dynamic Spread (`WeaponSpreadSolver`)**: Per-weapon `WeaponSpreadProfile` tracks hipfire/ADS base spread, fire bloom step, recovery cooldown delay, recovery speed, and locomotion/stance penalties (crouch bonus, sprint, airborne, hand-bag). Live `CurrentSpreadDegrees` is exposed for dynamic HUD crosshairs.
- **Smooth Spring Recoil (`CameraRecoilSolver`)**: Per-weapon `WeaponRecoilProfile` drives a velocity-continuous critically-damped `DampedSpring` for pitch and yaw kick, with soft headroom approaching `MaxVerticalClimb`, smooth apex turnaround without overshoot, and 1:1 mouse counter-pull absorption in `FPSCameraController`.
- **Timed weapon swap (server)**: a slot request is two replicated timed actions in `WeaponEquipmentState.Action`: `Holstering` (the active weapon's `HolsterDuration`, default 0.25 s; the active slot changes when it ends) then `Equipping` (the new weapon's `EquipDuration`, default 0.35 s). Firing, reloading and ADS wait for both. Rules live in `WeaponSwap.OnRequest`: a swap cancels a reload or an equip in progress, a second request mid-holster retargets it, asking for the current weapon mid-holster raises it back, and going down cancels the swap (current weapon kept). The hand-bag drop rule is checked when the swap is requested.
- **Weapon Mods v2 (`WeaponAttachmentDefinition` & `WeaponStatResolver`)**:
  - 5 attachment slots: `Magazine`, `Muzzle`, `Optic`, `Underbarrel`, `Stock` (enforcing one mod per slot).
  - Modifiers include damage, fire rate, magazine capacity, reload speed, `SpreadMultiplier`, `RecoilMultiplier`, `AdsSpeedMultiplier`, `NoiseRadiusMultiplier`, and `IsSuppressed` (plus visual/audio hooks `AttachmentPrefab`, `SocketName`, `OverrideFireAudio`, `SuppressMuzzleFlash`).
  - Example assets: `MOD_Muzzle_Silencer` (`IsSuppressed = true`, reduced acoustic radius), `MOD_Muzzle_Basic`, `MOD_Magazine_Extended`.
  - Gunfire publishes `GunfireNoiseEvent` (`Position`, `Radius`, `IsSuppressed`, `Shooter`) into `AIPerceptionBus`.
