# Animation system audit - 21 November 2026

Scope: everything that poses the player character, the first-person (FP) viewmodel and the weapons, for the
local owner and for observers. AI animation (`Human_AI.controller`) is out of scope except where noted.

Method: read every runtime and editor script under `Gameplay/Player/Animation`, `Gameplay/Combat/Weapons/Presentation`,
`Gameplay/Player/Combat`, `Content/Definitions/Weapons`; parsed `CHAR_PF_Player.prefab`, both pistol prefabs, the rifle
prefab, the three Animator Controllers and both presentation assets; read the 16 animation docs. Nothing was run in
the Editor or in Play Mode. Findings marked **(risk)** are reasoned from code, not reproduced.

---

## 1. What actually runs today

### 1.1 Three skeletons, three Animators, per character

```text
CHAR_PF_Player (root: 7 presentation components live here)
|
+-- Body  (Player_Body.fbx, Humanoid, Human_Body.controller)            <- everyone sees it; owner sees only its shadow
|     Layer 0  Locomotion       params from BodyAnimationDriver, replicated by NetworkAnimator
|     Layer 1  Upper_Body_Layer Weap_Hold / Weap_Reload, clips swapped per weapon by UpperBodyPoseController
|     RigBuilder (in this order)
|        UpperBodyRig    MultiAim on one chest bone -> BodyAimTarget (NetworkTransform, moved by PlayerAimTarget)
|        SupportHandRig  TwoBoneIK left arm -> LeftHandIK_target (child of right hand, snapped to weapon grip on equip)
|        OffHandRig      TwoBoneIK left arm -> OffHandIK_target (bag carry)          <- same bones as SupportHandRig
|     LateUpdate: HandGripPose curls left fingers (OffHandController)
|     Right hand: WeaponSocket -> world weapon
|
+-- World weapon  (WEAP_PF_Pistol_A, Pistol_A_World.controller on Weap_Rig)  <- observers see it; owner sees only its shadow
|     WeaponAnimator(View = World): Idle / Reload (Fire optional)
|
+-- FP viewmodel  (WEAP_FP_Pistol_A, owner only, arms + pistol in one rig, Pistol_A_FP.controller)
      AimMotionRoot  <- WeaponAimPose
        SwayRoot     <- WeaponLookSway
          MovementRoot <- WeaponMovementSway
            RecoilRoot <- WeaponRecoil
              model (instance of FP_..._Idle.fbx)   <- WeaponAnimator(View = FirstPerson): Idle / Fire / Reload
      LateUpdate: FirstPersonOffHand runs its own TwoBoneIK + HandGripPose on FP arm bones (bag carry)
```

### 1.2 Who writes what

| Concern | Writer(s) today | Reads from |
|---|---|---|
| Body locomotion params | `CharacterPresentationCapture` -> `BodyAnimationDriver` | LocomotionController event |
| Body locomotion on observers | PurrNet `NetworkAnimator` (owner auth, all params) | network |
| Body hold / reload clip choice | `UpperBodyPoseController` | `OnEquipmentChanged` event + `GameContent` registry |
| Body reload seek | `UpperBodyPoseController` | `NetworkTime - ActionStartedAt` |
| Upper body layer weight (downed) | `UpperBodyPoseController` via `NetworkAnimator.SetLayerWeight` | `PlayerDownedState` |
| Chest aim | `PlayerAimTarget` (owner) + `NetworkTransform` (observers) | camera |
| Chest aim on/off | `UpperBodyPoseController` (UpperBodyRig.weight) | reload / downed |
| Left hand IK constraint weight | `CharacterRigBinding.SetSupportHandGrip` (0 or 1) | equip |
| Left hand rig weight | `UpperBodyPoseController` (reload curve x off-hand availability) | ConfirmedState every frame |
| Left hand bag IK | `OffHandController` (OffHandRig.weight) | bag controller |
| Left fingers | `OffHandController` -> `HandGripPose` | carry weight |
| FP + world weapon clip choice | `WeaponAnimator` (on each weapon prefab) | `WeaponInstance.Definition.PresentationDefinition` |
| FP + world reload seek | `PlayerWeaponPresenter.SynchronizeReload` -> `WeaponInstance` -> `WeaponAnimator` | NetworkTime converted to `Time.unscaledTimeAsDouble` |
| Idle loaded vs empty | `WeaponAnimator.OnAmmoChanged` | ammo |
| ADS, sway, recoil | `PlayerWeaponPresenter` -> `FirstPersonWeaponMotion` -> 4 components | presenter input fields |
| ADS camera FOV | `PlayerWeaponPresenter` -> `FPSCameraController.SetAimPresentation` | `WeaponAimPose` |
| FP bag carry | `FirstPersonOffHand` | bag controller, camera, presenter |
| Owner shadow-only body/weapon, layers | `CharacterVisualVisibility` | presenter |

That is 17 runtime types, 3 controllers and 1 data asset per weapon, coordinated by events, `GetComponent` fallbacks,
two `DefaultExecutionOrder` values and implicit Unity update order.

---

## 2. Why it feels confusing: the core problems

### P1. "What is the character doing" is decided in three places

The reload is interpreted independently by:

1. `PlayerWeaponPresenter.SynchronizeReload` (gates on presented id + slot + revision, converts to unscaled local time),
2. `UpperBodyPoseController.HandleWeaponEquipmentChanged` (gates on EquipRevision + `isSpawned`, seeks with NetworkTime),
3. `UpperBodyPoseController.UpdateSupportHandWeight` (reads `ConfirmedState` every frame, evaluates the hand curve with NetworkTime).

`PlayerWeaponController` feeds the first by calling `_presenter.ApplyState` and the second by raising
`OnEquipmentChanged` right after. Each path has different validation and early returns, so they can disagree.

**(risk)** The body clip is seeked once and then advances on Animator unscaled time, while the support-hand curve is
re-evaluated every frame from NetworkTime. When the network clock corrects, the hand IK can re-engage while the
authored hand is still at the magazine.

### P2. "Where does clip X come from?" has a different answer per action

| Action | FP viewmodel | World weapon | Body |
|---|---|---|---|
| Idle (loaded) | FP controller default | World controller default | presentation `BodyHoldClip` |
| Idle (empty) | presentation `FirstPersonIdleEmptyClip` | presentation `WorldIdleEmptyClip` | (none) |
| Fire | FP controller only, speed 1.8 baked in the state | World controller, optional | (none) |
| Reload normal | presentation, falls back to controller | presentation, falls back to controller | presentation, falls back to body controller |
| Reload empty | presentation, falls back to normal | presentation, falls back to normal | presentation, falls back to normal clip + normal curve |
| Locomotion | n/a | n/a | body controller blend trees |
| Equip / holster / sprint / inspect | not implemented | not implemented | not implemented |

An artist has to know which of three places (controller, presentation asset, prefab "template slot") holds a clip
before they can change it. This is the single biggest readability problem.

### P3. The override-slot pattern is fragile and duplicated

`WeaponAnimator` and `UpperBodyPoseController` both serialize "Controller Template Slots" that must be the exact clip
the controller was authored with, so they can key an `AnimatorOverrideController` by clip name. If someone swaps the
controller's clip, the slot silently stops matching (override creation is skipped in `Awake`, and the warning only
appears on first fire/reload). The two classes even key differently: `[_reloadClip.name]` vs `[_holdClip]`.
Each new weapon needs its own controller pair plus correctly matched template slots on two prefabs.

### P4. The left arm has four writers and three weights

World body: authored upper-body clip, `SupportHandRig` IK, `OffHandRig` IK on the same bones (last rig layer wins),
then `HandGripPose` in LateUpdate. The weights come from three scripts: constraint weight 0/1 in
`CharacterRigBinding`, rig weight (curve x `SupportHandAvailability`) in `UpperBodyPoseController`, bag rig weight in
`OffHandController`. The only coupling between them is `OffHandController.SupportHandAvailability`.

FP viewmodel: authored clip, then a second, unrelated IK implementation (`TwoBoneIK` static class) plus `HandGripPose`
in `FirstPersonOffHand`. Two IK technologies solve the same problem.

### P5. The same feature is implemented twice for FP and body

`OffHandController` and `FirstPersonOffHand` duplicate about 15 tuning fields (carry offset, finger direction,
knuckle direction, curls, flip palm, bag sway, tilt share). Tuning will drift. `FirstPersonOffHand` also clones the
world bag at runtime with `Instantiate`.

### P6. The update order is implicit

Order today: `UpperBodyPoseController` at -100, presenter `Update` (ADS) and `LateUpdate` (sway/recoil) at 0,
Animator and Animation Rigging in between, `OffHandController.LateUpdate` (grip, bag placement) at 0,
`FirstPersonOffHand` at 100. Correctness depends on these being right and nothing documents the frame.

### P7. Dependencies are hidden

Most components resolve references with mixed `GetComponentInChildren` / `GetComponentInParent` fallbacks, so the
Inspector does not show the real wiring. Examples: `CharacterRigBinding` picks the first `Rig` it finds as the upper
body rig if unassigned (there are three); `UpperBodyPoseController` lives on `Mesh Root` and finds `NetworkAnimator`
downward; `PlayerAimTarget` (a NetworkBehaviour) sits on the `ChestAim` constraint object inside the rig.

Rig objects, `WeaponSocket` and `LeftHandIK_target` are added as overrides onto bones of the nested `Player_Body`
model. They do not exist in any asset you can open on its own and are easy to lose on model replacement.

### P8. `PlayerWeaponPresenter` does too many jobs

392 lines: Addressables loading and request versioning, view visibility, ADS state, ADS events, camera FOV, procedural
motion ticking, reload time conversion, ammo forwarding, fire and tracer routing. Animation changes and loading changes
collide in one file.

### P9. The docs describe history, not the system

16 animation documents (`Docs/Animation/*`, `FirstPersonViewmodels.md`, `Weapon-Animation-ADS-and-Mods.md`), written as
dated changelogs. Several contradict the code: `DUAL-VIEW.md` and `FirstPersonViewmodels.md` say the world weapon has
no mechanism or body reload (it has both) and point at an external Blender path that is no longer canonical.

---

## 3. Correctness and edge-case findings

| # | Finding | Where | Severity |
|---|---|---|---|
| C1 | Body clip and support-hand curve run on different clocks (see P1) | `UpperBodyPoseController` | risk |
| C2 | No unarmed state. With no weapon, `BindToEquipment` fails and the body keeps the last weapon's hold clip, chest aim stays on, support rig weight stays 1 (only the constraint weight is 0) | `UpperBodyPoseController`, `CharacterRigBinding` | real gap |
| C3 | Equip and holster pop instantly; no equip/holster clip or blend exists on any of the three views | all | gap |
| C4 | `NetworkAnimator` auto-syncs every parameter, including `BodyReloadSpeed`, which observers also write locally. Two writers, same value today | body | confusing |
| C5 | `NetworkAnimator.SetLayerWeight` is silently ignored on observers (`IsController` false). Works only because the owner's call replicates; the code reads as if it applies locally | `UpperBodyPoseController.ApplyPoseWeights` | confusing |
| C6 | Hip FOV is defined in three places: hard-coded `75f` four times in the presenter, `WeaponAimPose._hipFov = 90` (unused, as is `CurrentFov`), and the camera's base FOV | presenter, `WeaponAimPose`, `FPSCameraController` | bug-prone |
| C7 | The FP viewmodel mesh is a prefab instance of the FP **Idle animation FBX**. Re-exporting that clip re-imports the mesh the whole viewmodel is built on | `WEAP_FP_Pistol_A` | fragile |
| C8 | The debug rifle has no `WeaponAnimator`, no `WeaponAimPose`; its FP view is the world prefab dropped into the FP socket, so no FP arms and no ADS. The system has no explicit "no FP arms" mode, only a fallback | rifle assets, presenter | known placeholder |
| C9 | Swapping override clips while the state is playing (idle loaded to empty) can restart or pop the pose | `WeaponAnimator.OnAmmoChanged` | risk, verify |
| C10 | A fire event during reload clears `_reloadOwnsPlayback`; the reload visual is lost if gameplay ever allows that | `WeaponAnimator.OnFired` | low |
| C11 | Stale error text: "Upper body poses require Pistol Hold/Pistol Reload" while states are `Weap_Hold`/`Weap_Reload` | `UpperBodyPoseController.Awake` | low |
| C12 | Body controller has unused parameters `AnimationState` and `LocomotionPhase`; `Idle` duplicates `!IsMoving && IsGrounded` | `Human_Body.controller` | low |
| C13 | Chest MultiAim has a magic yaw offset (29.44) and +-180 limits, so the offset is tuned to one hold clip | prefab | low |
| C14 | No animation tests run in Unity's test runner. The "92 checks" live in `.codex` and `Tools/Animation` scripts outside `Assets/_Project/Tests`; only `BagSwayTests` is inside | tests | gap |

Edge cases with no explicit owner today: weapon switch mid-reload, downed mid-reload then revived, carrying a bag while
reloading, view finishes loading after the reload started, late join mid-reload, sprint/slide/jump in FP, teleport or
respawn reset, ownership change, Animator culling on observers.

---

## 4. Proposal: one state, three views, one data asset per weapon

### 4.1 Principles

1. **Gameplay is read once.** One component builds one plain struct per frame describing what the character is doing.
   No animation code reads `ConfirmedState`, `GameContent` or `NetworkTime` directly.
2. **One driver per skeleton.** Body, world weapon and viewmodel each have exactly one component that writes their
   Animator and their IK weights.
3. **Every clip comes from one place.** The weapon's animation asset, organized by action, one row per action listing
   all three tracks. Controllers hold structure only.
4. **The frame order is explicit.** One component calls the views in a fixed, documented order.
5. **Shared rules, per-view solvers.** Decisions (left-hand priority, carry pose tuning) are written once and fed to
   each view.

### 4.2 The state struct

```csharp
// Built once per frame by CharacterAnimationState.Build(...). Value type, no references, zero allocation.
public struct CharacterAnimationState
{
    // Locomotion (owner: from motor; observers: from NetworkAnimator params already replicated)
    public Vector2 MoveAxes;
    public float   PlanarSpeed;
    public bool    IsGrounded, IsCrouching, IsSprinting, IsSliding, IsDowned;

    // Weapon
    public WeaponAnimationSet Weapon;      // null = unarmed
    public WeaponAction       Action;      // Idle, Fire, Reload, Equip, Holster, Inspect
    public ReloadVariant      Variant;
    public float              ActionProgress; // 0..1, computed ONCE from the network clock
    public uint               ActionSequence; // changes when a new action starts (used to restart clips)
    public bool               MagazineEmpty;

    // Hands and aim
    public bool  CarryingHandBag;
    public float AimWeight;                // ADS 0..1
}
```

`ActionProgress` is the only clock. Every view seeks or evaluates curves from it, so body, weapon mechanism, viewmodel
and hand curve cannot drift apart. Late join, late view load and visual recreation all work the same way: seek to the
current progress.

### 4.3 The three views

```text
                     PlayerFacade / gameplay
                              |
                  CharacterAnimationPipeline         (one component, owns the frame order)
                   |   builds CharacterAnimationState
     +-------------+----------------+----------------------+
     |                              |                      |
BodyAnimationView            WeaponMechanismView     ViewmodelView (owner only)
 - locomotion params          - idle / empty idle     - authored clip by action
 - upper body action clip     - action clip seek      - procedural stack (ADS, sway, recoil)
 - chest aim weight                                   - left hand via LeftHandPolicy
 - left hand via LeftHandPolicy
```

Each view implements:

```csharp
public interface ICharacterAnimationView
{
    void Bind(WeaponAnimationSet weapon);              // on equip: install clips, calibrate grips
    void ApplyAnimation(in CharacterAnimationState s); // Update: parameters, clip choice, seek
    void ApplyCorrections(in CharacterAnimationState s, float deltaTime); // LateUpdate: procedural, IK, grip
    void ResetPose();
}
```

What collapses into what:

| New | Replaces |
|---|---|
| `CharacterAnimationPipeline` | the reload logic in `PlayerWeaponPresenter`, `UpperBodyPoseController` event handling, `CharacterPresentationCapture`, scattered execution orders |
| `BodyAnimationView` | `BodyAnimationDriver`, `UpperBodyPoseController`, rig-weight parts of `CharacterRigBinding` and `OffHandController` |
| `WeaponMechanismView` | `WeaponAnimator` with `View = World` |
| `ViewmodelView` | `WeaponAnimator` with `View = FirstPerson`, `FirstPersonWeaponMotion`, IK part of `FirstPersonOffHand` |
| `LeftHandPolicy` (plain C#) | the weight coupling between `UpperBodyPoseController`, `OffHandController`, `CharacterRigBinding` |
| `CarryPoseSettings` (ScriptableObject) | the duplicated tuning in `OffHandController` and `FirstPersonOffHand` |
| `WeaponViewLoader` | loading/versioning/visibility half of `PlayerWeaponPresenter` |
| `AimPresentation` | ADS state, ADS events and camera FOV half of `PlayerWeaponPresenter` |

The procedural components (`WeaponAimPose`, `WeaponLookSway`, `WeaponMovementSway`, `WeaponRecoil`, `WeaponSpring`)
are already small and well separated. Keep them; only their caller changes.

### 4.4 One animation asset per weapon

Replace `WeaponPresentationDefinition` + per-weapon controllers + prefab template slots with:

```text
WeaponAnimationSet  (e.g. ANIMSET_Pistol_A)
  Holding family      : Pistol            (enum, not free text)
  Body hold           : Body_Pistol_A_Hold
  Actions
    Idle         | Viewmodel: FP_Idle        | Mechanism: WEP_Idle        | Body: -                | Left hand: 1
    Idle Empty   | Viewmodel: FP_Idle_Empty  | Mechanism: WEP_Idle_Empty  | Body: -                | Left hand: 1
    Fire         | Viewmodel: FP_Fire        | Mechanism: WEP_Fire        | Body: (optional)       | Left hand: 1
    Reload       | Viewmodel: FP_Reload      | Mechanism: WEP_Reload      | Body: Body_Reload      | Left hand: curve
    Reload Empty | Viewmodel: FP_Reload_Empty| Mechanism: WEP_Reload_Empty| Body: Body_Reload_Empty| Left hand: curve
    Equip        | ...
    Holster      | ...
  Fallback rule: an empty cell uses the row above it in the same column (written once, in one method).
```

```csharp
[Serializable] public struct WeaponActionClips
{
    public AnimationClip Viewmodel;
    public AnimationClip Mechanism;
    public AnimationClip Body;
    public AnimationCurve LeftHandWeight; // x = action progress, y = IK weight; empty = 1
}
```

Controllers become generic and shared, one per skeleton type, never per weapon:

- `Viewmodel_Generic.controller`: states `Idle`, `Action` (speed parameter), placeholder clips `SLOT_Idle`, `SLOT_Action`.
- `WeaponMechanism_Generic.controller`: same two states.
- `Human_Body.controller`: locomotion as today; upper body layer states `Hold`, `Action` with `SLOT_Hold`, `SLOT_Action`.

One small helper owns every override:

```csharp
// The only place that knows placeholder clip names. Validated in the Editor.
public sealed class AnimatorClipSlots
{
    public AnimatorClipSlots(Animator animator, AnimatorSlotNames names) { ... }
    public void Set(AnimatorSlot slot, AnimationClip clip) { ... } // no-op if unchanged
}
```

No more serialized "template slot" fields on prefabs. "Where does clip X come from?" now has one answer: the
weapon's animation set, row = action, column = skeleton.

**Option B (consider later):** drive the viewmodel and mechanism with a two-input `AnimationMixerPlayable` instead of
controllers. It removes the override layer entirely and gives exact `SetTime` seeking, at the cost of not being
editable in the Animator window. Recommended only if the generic controllers still feel heavy after phase 2.

### 4.5 Left hand: one decision, ordered by priority

```csharp
// Pure function, unit-testable. Both views call it and apply the result with their own solver.
public static LeftHandTarget Resolve(in CharacterAnimationState s)
{
    if (s.IsDowned)            return LeftHandTarget.Free;
    if (s.CarryingHandBag)     return LeftHandTarget.CarryBag(weight: 1f);
    if (s.Weapon == null)      return LeftHandTarget.Free;
    var curve = s.Weapon.ClipsFor(s.Action, s.Variant).LeftHandWeight;
    return LeftHandTarget.WeaponGrip(weight: Evaluate(curve, s.ActionProgress));
}
```

On the body, one `Rig` with one `TwoBoneIKConstraint` whose target is blended between the grip target and the carry
target, instead of two rigs fighting over the same bones. The constraint weight stays 1; only the rig weight moves.
On the viewmodel keep the existing `TwoBoneIK` static solver (no RigBuilder needed per viewmodel prefab), fed by the
same decision. `HandGripPose` stays as the shared finger solver. Carry tuning lives in one `CarryPoseSettings` asset
with an FP section and a body section if they really must differ.

### 4.6 The frame, written down

```text
Update        Pipeline.Build state
              Body.ApplyAnimation        (params, upper-body action seek, rig weights)
              Mechanism.ApplyAnimation   (idle/action seek)
              Viewmodel.ApplyAnimation   (idle/action seek, ADS target)
--- Unity: Animator + Animation Rigging evaluate ---
LateUpdate    Camera has its final rotation (camera runs before the pipeline)
              Body.ApplyCorrections       (finger grip, bag placement)
              Viewmodel.ApplyCorrections  (ADS, sway, recoil roots, then FP left hand IK, finger grip)
```

One `[DefaultExecutionOrder]` on the pipeline, none anywhere else. This table goes at the top of the new doc.

### 4.7 Prefab layout

```text
CHAR_PF_Player
  Character (motor, camera rig, ViewmodelSocket)
  Presentation                 <- CharacterAnimationPipeline, WeaponViewLoader, AimPresentation, CharacterVisualVisibility
    Body (prefab variant CHAR_Body_Human)   <- BodyAnimationView, Animator, NetworkAnimator, RigBuilder
      ...bones... RightHand/WeaponSocket, RightHand/LeftHandGripTarget
      Rigs/UpperBodyAim, Rigs/LeftHand
      AimTarget (NetworkTransform)
```

`CHAR_Body_Human` is a prefab variant of `Player_Body.fbx` that owns the sockets and rigs, so they are visible,
diffable and survive a model swap. All references are assigned in the Inspector; `GetComponent` fallbacks are removed
and replaced by `OnValidate` errors.

For each weapon:

```text
WEAP_FP_<Name>     viewmodel root: ViewmodelView, procedural roots, model from FP_<Name>_Model.fbx (mesh + rig, no clips)
WEAP_PF_<Name>     world root: WeaponMechanismView, mesh, FirePoint, LeftHandGrip
ANIMSET_<Name>     all clips
WEAP_<Name>        gameplay definition, references the two prefabs and the set
```

### 4.8 Names

One `AnimatorIds` static class holds every parameter hash, state name and slot name. The Editor validator checks each
controller against it. FP arm bone names move from strings on `FirstPersonOffHand` to transform references on the
viewmodel prefab (assigned once per prefab, validated).

---

## 5. Edge cases, and who owns them after the change

| Case | Today | Proposed owner and behavior |
|---|---|---|
| Unarmed | body keeps last hold clip | `Weapon == null`: body upper layer weight 0, aim rig 0, hand Free |
| Equip / holster | instant pop | `Action = Equip/Holster` rows in the set; pipeline blocks fire until progress 1 (gameplay already owns timing) |
| Switch mid-reload | each consumer cancels on its own rule | new `ActionSequence` + new set: every view `Bind` then seek 0 |
| Reload cancelled | Idle crossfade in two places | `Action = Idle`: every view crossfades with one shared duration constant |
| Downed mid-reload, then revived | handled in body only | `IsDowned`: body upper layer 0, hand Free; viewmodel hidden or lowered by one rule |
| Bag carry + reload | curve x availability, two rigs | `LeftHandPolicy` priority: bag wins, reload left hand stays free |
| View loads after action started | presenter converts clocks | view seeks to `ActionProgress` on `Bind` |
| Late join mid-reload | separate logic per consumer | same as above, nothing special |
| Fire during reload | reload visual lost | Fire ignored by views while `Action = Reload` (gameplay already forbids it) |
| Weapon without FP arms | world prefab dropped in FP socket | explicit `HasViewmodel = false` on the set: show world model on socket, ADS disabled, one log line |
| Sprint / slide / jump in FP | none | optional rows `Sprint`, `Airborne` on the viewmodel; procedural lowering as fallback |
| Teleport / respawn | `ResetPose` scattered | `Pipeline.ResetAll()` calls `ResetPose` on every view |
| Ownership change | presenter clears visuals | pipeline re-`Bind`s views for the new role |
| Observer culling | owner forced to AlwaysAnimate, observers default | unchanged, documented in the visibility section |
| Time scale / pause | Animators on unscaled time, curve on network time | everything from `ActionProgress`; Animators keep unscaled time |

---

## 6. Migration plan (each phase ships and plays on its own)

**Phase 0 - stop the bleeding (small, low risk)**
- Fix C2 (unarmed), C6 (one hip FOV source), C11, C12.
- Replace the 16 docs with one `Docs/Animation/README.md` describing the system as it is (frame table, writer table,
  clip-source table). Move the rest to `Docs/Animation/History/`.
- Move the existing animation checks that still compile into `Assets/_Project/Tests` (EditMode where possible).

**Phase 1 - one state, one clock**
- Add `CharacterAnimationState` and `CharacterAnimationPipeline`.
- Make `UpperBodyPoseController` and the presenter's reload path read `ActionProgress` instead of computing time.
- Tests: progress from network time, variant fallback, sequence restart, downed, unarmed.

**Phase 2 - one data asset, generic controllers**
- Add `WeaponAnimationSet` and `AnimatorClipSlots`; migrate Pistol A and the rifle (serialized-rename discipline:
  `FormerlySerializedAs`, back up assets first).
- Collapse `Pistol_A_FP`/`Pistol_A_World` into the generic controllers; delete template slot fields.
- Give the FP viewmodel a model-only FBX (C7).

**Phase 3 - three views**
- Split `PlayerWeaponPresenter` into `WeaponViewLoader` + `AimPresentation`.
- Introduce `BodyAnimationView`, `WeaponMechanismView`, `ViewmodelView`; retire the replaced classes.

**Phase 4 - left hand**
- `LeftHandPolicy` + single body hand rig + `CarryPoseSettings`; merge the two off-hand components.

**Phase 5 - prefab cleanup**
- `CHAR_Body_Human` variant with sockets and rigs; `Presentation` child; remove `GetComponent` fallbacks; validator
  updated to the new layout.

Phases 0 and 1 remove most of the day-to-day confusion. Phase 2 is the biggest win for authoring.

---

## 7. What is already good and should stay

- Gameplay owns timing, ammo and variant; animation only consumes confirmed state. Keep that boundary.
- `WeaponVisualBinding` resource ownership and the request versioning in the presenter are careful and correct.
- The procedural FP stack (one transform root per effect, spring solver) is clean and easy to tune.
- `CharacterVisualVisibility` (owner shadow-only body and weapon, viewmodel layer) is a sound policy.
- All character clips copy the avatar from `Player_Body.fbx`; root motion is disabled and checked.
- `HandGripPose` is rig-agnostic and reusable.
- The Blender export panel and backup flow; keep it, point it at the new set asset in phase 2.
