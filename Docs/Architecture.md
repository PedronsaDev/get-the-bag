# Get The Bag — Architecture Guide

Start here when joining the project. Custom source lives under `Assets/_Project/Scripts`, separated by assembly definitions (`.asmdef`) that enforce dependency direction.

## Living Documentation Index

| Document | Covers |
| :--- | :--- |
| [Architecture.md](Architecture.md) | Assembly map, startup/scene flow, module ownership, persistence, URP outline & animation handoff |
| [Conventions.md](Conventions.md) | Naming, asset prefixes, `AppLog`, UI Toolkit, Unity 6 APIs, coding rules |
| [PurrNet.md](PurrNet.md) | PurrNet 1.24.1 authority matrix, SyncVars/RPCs, scene sync, static resets |
| [Gameplay-Loops.md](Gameplay-Loops.md) | Intro → Hideout → Heist → Extraction, movement/slide/vault, bag loop, health/armor/downs, gunplay & weapon mods |
| [AI-System.md](AI-System.md) | Collapsed threat/wave director, lean AI prefabs, combat/cover, silencer stealth, escaping civilians |
| [HUD-Contracts.md](HUD-Contracts.md) | Live read-only gameplay seams and binding examples for the HUD |

> **Animation Remake Boundary**: The player character / first-person viewmodel 3-animator system is scheduled for a dedicated remake by another agent. Do not expand the legacy 3-animator architecture; see [Animation-Audit-2026-11-21.md](Animation-Audit-2026-11-21.md) and [Animation/README.md](Animation/README.md) for current animation contracts and handoff details.

---

## Custom Assembly Map (23 Assemblies)

Validate after any `.asmdef` change with `powershell -File Tools/Validate-Assemblies.ps1`.

### Runtime (12)

| Assembly | Root Namespace | Folder (`Assets/_Project/Scripts/...`) | Owns |
| :--- | :--- | :--- | :--- |
| `Project.Logging` | `Project.Logging` | `Runtime/Infrastructure/Logging` | Channel-filtered `AppLog` |
| `Project.Core` | `Project.Core` | `Runtime/Foundation/Core` | Shared contracts (`IInteractable`, `IThreatStatus`, `PlayerIdentifier`, `UIBlockerSystem`, `DampedSpring`, `CameraRig`, `RaidLifecycle`, `Input` types) |
| `Project.Content` | `Project.Content` | `Runtime/Content` | Synchronous `ContentCatalog` / `GameContent`, all `ScriptableObject` definitions (`Weapons`, `Loot`, `Levels`, `AI`) & registries |
| `Project.Persistence` | `Project.Persistence` | `Runtime/Infrastructure/Persistence` | Atomic single-file `FileDataHandler` + `DataPersistenceManager` (`IDataPersistence`) |
| `Project.Networking` | `Project.Networking` | `Runtime/Infrastructure/Networking` | `ConnectionStarter`, `SteamSession`, `NetworkSceneCoordinator`, `LevelReadyGate`, `NetworkCommands` |
| `Project.Combat` | `Project.Combat` | `Runtime/Gameplay/Combat` | `HealthComponent`, `Hitbox`, `HitscanUtility`, `WeaponSpreadSolver`, `CameraRecoilSolver`, `BulletTracers`, weapon presentation |
| `Project.Loot` | `Project.Loot` | `Runtime/Gameplay/Loot` | `LootInteractable`, `WorldDuffleBag`, `LootSpawnPlanner`, `LootSpawnService`, `DuffleBagItems` |
| `Project.Player` | `Project.Player` | `Runtime/Gameplay/Player` | `PlayerFacade`, `LocalPlayerContext`, `LocalPlayerInputProvider`, `LocomotionController` + `LocomotionSlideSolver` + `VaultDetector`/`VaultMotion`, `PlayerHealthSystem`, `PlayerWeaponController`, `PlayerDuffleBagController`, `PlayerInteractor`, `PlayerProfileManager` |
| `Project.Match` | `Project.Match` | `Runtime/Gameplay/Match` | `RaidManager`, `RaidEventChannel`, `MatchRules`, `ExtractionZone`, `AreaPlayerDetector`, `SpawnPoint`, `ValidatedSpawnPointProvider`, `LevelLaunchController`, `LootSpawnDirector` |
| `Project.AI` | `Project.AI` | `Runtime/Gameplay/AI` | `RaidThreatDirector` + `RaidThreatState`, `AIBrain`, `AIBlackboard`, perception, locomotion, cover, combat/investigate/patrol/flee states, `AIEscapePoint`, `CivilianWatchEvaluator` |
| `Project.UI` | `Project.UI` | `Runtime/Presentation/UI` | Runtime uGUI/TMP HUD widgets (`PlayerHUDBinder`, `PlayerHealthUI`, `WeaponAmmoUI`, `DuffleBagUI`, `RaidUI`, `SecuredHaulUI`, `ThreatHudUI`, `RaidResultsUI`, `IntroScreenController`) |
| `Project.Bootstrap` | `Project.Bootstrap` | `Runtime/Application/Bootstrap` | `GameBootstrap`, `GameLifetime`, `SceneBootstrapper` |

### Editor, Development & Tests (11)

- **Editor (6)**: `Project.Core.Editor`, `Project.Logging.Editor`, `Project.Weapons.Editor`, `Project.Loot.Editor`, `Project.AI.Editor`, `Project.Hub.Editor` — all built with **UI Toolkit**.
- **Development (1)**: `Project.Development` (`DEV_` helpers, `WorldAnnotation`, `SceneTestHarness`).
- **Tests (4)**: `Project.AI.Tests.EditMode`, `Project.AI.Tests.PlayMode`, `Project.Match.Tests.EditMode`, `Project.Player.Tests.EditMode`.

### Dependency Rules
- `Project.Bootstrap` coordinates startup across modules; **gameplay assemblies must never reference `Project.Bootstrap`**.
- `Project.Content` exposes synchronous registries to gameplay without reverse dependencies.
- `Project.UI` observes gameplay contracts and never owns gameplay rules.
- `Project.AI` publishes read-only threat status via `Project.Core.Raid.ThreatStatus.Current` (`IThreatStatus`), avoiding circular dependencies with `Project.Match` and `Project.UI`.

---

## Startup, Scene Order & Content Loading

### Build Scene Order
1. `Scene_Bootstrap` — initializes `GameBootstrap`, loads `ContentCatalog` synchronously, spawns persistent `[CORE_SERVICES]` and `UIRoot`, loads player profile, then routes to `Scene_Intro`.
2. `Scene_Intro` — `IntroScreenController` (splash / press-any-key / solo-hideout entry), starts host/Steam session and transitions to `Scene_Hub`.
3. `Scene_Hub` — solo hideout where Steam friends can join; level selection transitions all connected peers via `NetworkSceneCoordinator`.
4. `Scene_Bank` — playable heist scene (`LevelReadyGate` → `RaidManager` → `ExtractionZone` → `RaidResultsUI` → `Scene_Hub`).

### Direct Synchronous Content Catalog
Local gameplay definitions (`WeaponRegistry`, `WeaponAttachmentRegistry`, `LootRegistry`, `LevelRegistry`) load synchronously from `Resources/ContentCatalog` via `GameContent.Initialize()`. Local Addressables overhead was removed for synchronous zero-latency access during gameplay and tests.

### Persistence
`DataPersistenceManager` serializes all `IDataPersistence` participants (including unified `PlayerProfile`: name, scrip, settings) through a single atomic `FileDataHandler`: writes to a temp file, validates JSON, atomically replaces the primary save, and keeps a `.bak` fallback for corruption recovery.

### Core Shared Utilities
- **Analytical Springs (`Project.Core.Math.DampedSpring`)**: frame-rate-independent critically/under/over-damped spring math shared by camera recoil, weapon sway, and bag sway.
- **UI Input Blocking (`Project.Core.UI.UIBlockerSystem`)**: LIFO stack of `IInputBlocker` / `InputBlockerUI` modals that centrally manage movement/look/action suppression, Escape ordering, and hardware cursor lock.
- **URP Outlines (`Plugins.Outline.MeshOutline`)**: owns **stencil bit 0**; use `SetHighlighted(bool)` at runtime, disable Batching Static on outlined meshes, and bake readable outline data (`Assets/_Project/Art/Generated/Outlines`) whenever source models change.
