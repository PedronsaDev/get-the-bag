# Coding, Naming & Unity 6 Conventions

Follow these rules for every script, asset, scene, and editor tool.

## Coding Principles
- **Composition over monoliths**: Keep classes small and single-responsibility. Extract focused pure solvers (e.g., `PlayerVitalsModel`, `LocomotionSlideSolver`, `WeaponSpreadSolver`, `CameraRecoilSolver`, `RaidThreatState`, `CivilianWatchEvaluator`) so rules are testable in EditMode without scene/network boilerplate.
- **Readability over cleverness**: Write plain English code. Avoid deeply nested ternaries, speculative wrappers, or unused abstractions.
- **Strict reuse**: Reuse existing modules (`DampedSpring`, `HitscanUtility`, `PlayerStanceOrigin`, `UIBlockerSystem`, `GameContent`).
- **Zero hot-path GC allocations**: Avoid LINQ, closures, `params` allocations, or string formatting per frame in `Update`/`FixedUpdate` or Editor gizmos. Prefer `RaycastNonAlloc` / `OverlapSphereNonAlloc` and `TMP_Text.SetText`.

## Mandatory Logging (`AppLog`)
Never use raw `Debug.Log`, `Debug.LogWarning`, or `Debug.LogError` in runtime or editor game code. Always use `Project.Logging.AppLog` with the matching `LogChannel` and Unity `context` object:

| Channel | Use For |
| :--- | :--- |
| `LogChannel.Network` | Scene loading, PurrNet RPCs, sync state, Steam/connections |
| `LogChannel.Match` | Raid timer, extraction/infil zones, payouts, round states |
| `LogChannel.Combat` | Weapons, ballistics, recoil/spread, hitboxes, damage, health |
| `LogChannel.Player` | Locomotion, camera, bag loop, interactions, profile |
| `LogChannel.AI` | Perception, threat/waves, navigation, combat/stealth/civilian states |
| `LogChannel.UI` | Menus, HUD widgets, prompts, input blockers |
| `LogChannel.Persistence` | Save/load, atomic file writes, backup recovery |
| `LogChannel.Audio` | Sound events, banks, mixer changes |
| `LogChannel.Editor` | Inspectors, validators, scene tools |
| `LogChannel.General` | Engine/utility diagnostics |

Guard high-frequency diagnostics with `AppLog.IsChannelEnabled(channel)`.

## Unity 6 & Project-Specific Rules
- **Object finding**: Use `FindAnyObjectByType<T>()` (never `FindFirstObjectByType<T>()`). Use `FindObjectsByType<T>()` or `FindObjectsByType<T>(FindObjectsInactive.Include)` (no deprecated `FindObjectsSortMode`).
- **Debug build checks**: Use `Debug.isDebugBuild`, never `#if DEVELOPMENT_BUILD`.
- **Physics namespace shadowing**: `Project.Core.Physics` shadows `UnityEngine.Physics` inside `Project.Core.*`. Always alias `using UnityPhysics = UnityEngine.Physics;` or qualify explicitly.
- **Serialized field renames**: Always add `[FormerlySerializedAs("oldName")]` and a null-healing fallback in `Awake()` (`GetComponent<T>() ?? GetComponentInChildren<T>(true)`) so prefabs (`CHAR_PF_Player`, `UIRoot`, AI prefabs) never lose references.
- **Static resets**: Any mutable static state or event must register a `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]` reset method so Enter Play Mode without Domain Reload stays deterministic.
- **Package immutability**: Never edit files under `Library/PackageCache` or third-party packages to implement game features.

## UI & Editor Tooling Rules
- **Editor tooling**: **UI Toolkit ONLY** (`UnityEngine.UIElements`, `UnityEditor.UIElements`). Never use legacy IMGUI (`OnGUI`, `OnInspectorGUI`, `GUILayout`, `EditorGUILayout`). SceneView `Handles` stay in `OnSceneGUI` / `[DrawGizmo]`, and gizmo drawers must cache `GUIStyle`s and never allocate `new SerializedObject(...)` per frame.
- **Runtime UI**: uGUI + TextMeshPro. Any fullscreen menu/modal inheriting `InputBlockerUI` or implementing `IInputBlocker` MUST block gameplay actions (`_blocksActions = true` / `BlocksActions => true`).

## Folders & Scripts
- No spaces or `&` in folders under `Assets/_Project`; use PascalCase.
- Group by asset type first (`Prefabs`, `Data`, `Animations`, `Art`), then feature (`Loot`, `Weapons`, `AI`).
- Keep `Resources/` strictly for string-loaded assets (`ContentCatalog`, `UIRoot`, `[CORE_SERVICES]`, `EventChannels/RaidEventChannel`).
- Editor scripts live strictly under `Assets/_Project/Scripts/Editor/<Feature>` in an Editor-only `.asmdef`.
- One public type per file matching the file name. Development helpers use `DEV_` prefix under `Scripts/Development`.
- Always move or rename Unity assets with their `.meta` file (or via Unity Editor) to preserve GUIDs.

## Asset Prefixes

Format: `PREFIX_Name_Variant` (`Name` in PascalCase, `Variant` as `A`, `B`, or descriptive word).

### Data (`Assets/_Project/Data/`)
| Prefix | Asset Type | Example |
| :--- | :--- | :--- |
| `WEAP_` | `WeaponDefinition` | `WEAP_Pistol_A` |
| `WEAPPRES_` | `WeaponPresentationDefinition` | `WEAPPRES_Pistol_A` |
| `CHARVIS_` | `CharacterVisualDefinition` | `CHARVIS_Player_A` |
| `MOD_` | `WeaponAttachmentDefinition` | `MOD_Muzzle_Silencer` |
| `LOOT_` | `LootDefinition` | `LOOT_GoldBar` |
| `POOL_` | `LootPool` | `POOL_Vault` |
| `ARCH_` | `AIArchetypeConfig` | `ARCH_Cop_A` |
| `WAVES_` | `AIWaveConfig` | `WAVES_Default` |
| `CROSS_` | `CrosshairStyle` (`Data/UI/Crosshairs`) | `CROSS_Default` |
| `LVL_` | `LevelDefinition` | `LVL_Bank` |
| `ANIMSET_` | `ItemAnimationSet` (`Data/Items/AnimationSets`) | `ANIMSET_Pistol_A` |

### Prefabs (`Assets/_Project/Prefabs/`)
| Prefix | Folder | Example |
| :--- | :--- | :--- |
| `CHAR_PF_` | `Player` | `CHAR_PF_Player` |
| `CHAR_FP_` | `Player` (first-person hands and arms) | `CHAR_FP_Hands`, `CHAR_FP_Arms` |
| `WEAP_PF_` / `WEAP_FP_` | `Weapons/<Class>` | `WEAP_PF_Pistol_A`, `WEAP_FP_Pistol_A` |
| `WEAP_FPItem_` | `Weapons/<Class>` (item model held by `CHAR_FP_Hands`) | `WEAP_FPItem_Pistol_A` |
| `LOOT_PF_` | `Loot/<Category>` | `LOOT_PF_GoldBar`, `LOOT_PF_WorldDuffleBag` |
| `AI_PF_` | `AI/Types` | `AI_PF_TestEnemy_A`, `AI_PF_Civilian_A` |
| `MATCH_PF_` | `Match` | `MATCH_PF_ExtractionZone` |
| `CAM_PF_` | `Camera` | `CAM_PF_CameraRig` |
| `DEV_PF_` | `Development` | `DEV_PF_DamagePopup` |
| `FX_PF_` | `Art/VFX` | `FX_PF_MuzzleFlash` |

### Art, Animation & Scenes
- **Art**: `M_` Material, `T_` Texture (`_D`, `_N`, `_M`), `SM_` Static mesh, `ICON_` Editor sprite.
- **Animation**: `Body_` full-body, `FP_` first-person arms, `WEP_` weapon mechanism, `REF_` reference; controllers `<Subject>_<View>.controller`.
- **Scenes**: `Scene_<Name>` (core startup in `Scenes/Core/`, playable scenes in `Scenes/`, test gyms in `Scenes/Dev/Scene_Gym_<Topic>`).
