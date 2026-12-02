# AI System Architecture

The AI system (`Project.AI`) runs **strictly on the server** (`if (!isServer) return;`), replicating movement, animation, health, and fire feedback to clients.

---

## 1. Threat & Wave Management (`RaidThreatDirector` + `RaidThreatState`)

All heist-level alarm state, assault wave progression, police spawning, and combat attack-slot coordination live in a single server-authoritative `NetworkBehaviour` (`RaidThreatDirector` on `[CORE_SERVICES]`) backed by pure, EditMode-testable logic (`RaidThreatState`):

- **Dormant outside raids**: Automatically resets and stays idle in `Scene_Bootstrap`, `Scene_Intro`, and `Scene_Hub`; only ticks while `RaidLifecycle.AllowsAI` is true.
- **Threat Phases (`ThreatPhase`)**:
  1. `Stealth` — guards patrol/investigate; civilians roam/idle.
  2. `Alarmed` — alarm raised (`AlarmReason`: `0=GuardAlerted`, `1=BodyFound`, `2=CivilianCall`, `3=CivilianKilled`, `4=CivilianEscaped`), countdown until first police arrival.
  3. `Assault` — spawns police waves from `AIWaveConfig` (`WAVES_Default`), caps simultaneous living units, increments `AssaultNumber`.
  4. `Break` — temporary breathing room between assaults.
  5. `FinalPush` — triggered during `RaidPhase.Extraction` for continuous pressure until exfil resolves.
- **Fail-open attack slots**: Limits simultaneous active shooters around players to prevent instant unfair melt, while failing open cleanly in isolated scenes or tests without a director.
- **Cross-assembly status**: Implements `IThreatStatus` and publishes itself to `ThreatStatus.Current` for `RaidManager` and `ThreatHudUI`.

---

## 2. Lean AI Agent Architecture

Each AI prefab (`AI_PF_TestEnemy_A`, `AI_PF_TestEnemy_B`, `AI_PF_Civilian_A`) carries **4 networked components**:
1. `AIBrain` (`NetworkBehaviour`) — owns activation, state machine ticking, and `RpcPlayFireFeedback`.
2. `HealthComponent` (`NetworkBehaviour`) — authoritative HP, hitboxes (`Head=2.0x`, `Core=1.0x`, `Limb=0.75x`), death event.
3. `NetworkTransform` — root transform sync.
4. `NetworkAnimator` — drives `Human_AI` Animator (`Speed` parameter wired in `AIDeathRagdoll`).

All subsystems are plain `MonoBehaviour`s activated and deactivated by `AIBrain`:
- `AINavMeshLocomotion` — safe `NavMeshAgent` wrapper.
- `AIVisionSensor` — cone + distance + occlusion sight checks, prioritizing standing players over downed ones.
- `AITargetMemory` — subscribes to `AIPerceptionBus` while alive/active (unsubscribes immediately on death/stand-down so dead guards never leak perception), decays suspicion, and writes into `AIBlackboard`.
- `AIAimLookController` — turns body/aim toward target.
- `AIWeaponExecutor` — server hitscan firing via shared `HitscanUtility`, triggering `AIBrain.RpcPlayFireFeedback` so all clients render `BulletTracers`, muzzle flash, and weapon audio.
- `AIDeathRagdoll` — drives locomotion `Speed` parameter while alive and cleanly transitions to `Ragdoll` on death.

### Unified Belief Store (`AIBlackboard`)
`AIBlackboard` is the single runtime state store per agent (`HasTargetPosition`, `LastKnownTargetPosition`, `HasLineOfSight`, `SuspicionLevel`, `LastSeenTimestamp`, `CurrentTarget`, `AssignedCover`).

---

## 3. Archetypes & Behavior States

Configured via `AIArchetypeConfig` (`ARCH_Cop_A`, `ARCH_Cop_B`, civilian archetypes) with role enum `AIRole` (`Guard`, `Police`, `Civilian`, `Pedestrian`):

| State | Used By | Behavior |
| :--- | :--- | :--- |
| `AIIdleState` | All | Stationary watch or idle |
| `AIPatrolState` | Guard | Loops or ping-pongs `AIPatrolPath` waypoints while unaware |
| `AIInvestigateState` | Guard, Police | Moves to suspicious stimulus origin (e.g., suppressed shot or glimpse) and performs a look-sweep before standing down |
| `AICombatState` | Guard, Police | Evaluates nearby cover via static `CoverRegistry` (rejecting peek-less high cover), advances/peeks to engage, and **auto-flanks** whenever LOS stays blocked `> 2.5 s` so enemies never freeze behind walls |
| `AIFleeState` | Civilian, Pedestrian | Reacts to danger, calls police, cowers, or opportunistically escapes (civilians never allocate `AICombatState`) |

---

## 4. Silencer-Aware Stealth Rules

Gunfire publishes `GunfireNoiseEvent` (`Radius`, `IsSuppressed`) through `AIPerceptionBus` into `StimulusPayload`:

- **Suppressed gunfire (`IsSuppressed == true`)**:
  - Smaller acoustic radius resolved from `WeaponStatResolver` (`MOD_Muzzle_Silencer`).
  - Guards within earshot become **Suspicious** and transition to `AIInvestigateState` (move to sound origin and sweep the area) instead of raising an instant global alarm.
  - Global alarm only triggers if they visually confirm an armed player, discover a corpse, or survive non-fatal damage and alert.
- **Unsuppressed gunfire (`IsSuppressed == false`)**:
  - Large acoustic radius (e.g., `35–45 m`).
  - Guards alert immediately and converge; confirmed loud combat raises global alarm (`GuardAlerted`). Civilians in earshot panic immediately.

---

## 5. Opportunistic Escaping Civilians

Owned by `AIFleeState`, `CivilianWatchEvaluator`, and scene markers `AIEscapePoint` & `AIPhonePoint`:

1. **Phone calls only in Stealth**: Panicked civilians seek an `AIPhonePoint` to call police (`AlarmReason.CivilianCall`) **only while `ThreatPhase == Stealth`**. Once loud, they focus purely on survival/escape.
2. **Cowering & Intimidation**: When confronted or cornered, civilians drop prone/cowering. `CivilianWatchEvaluator` checks whether any living player is within intimidation radius (`6 m`) OR looking roughly toward the civilian (`cos(50°)` cone with unobstructed LOS).
3. **Unwatched Escape Rule**: If left **unwatched** for a randomized grace window (`4–8 s`), the civilian **stands back up and bolts** — heading for an `AIPhonePoint` (if still Stealth), cover, or the nearest `AIEscapePoint` (street/map exits).
4. **Map Escape Alarm**: Reaching an `AIEscapePoint` during Stealth triggers `AlarmReason.CivilianEscaped` and despawns/escapes the civilian. Unreachable NavMesh flee retries are capped so civilians never loop infinitely.
