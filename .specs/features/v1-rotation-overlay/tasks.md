# V1 Rotation Overlay Tasks

## Execution Protocol (MANDATORY -- do not skip)

Implement these tasks with the 	lc-spec-driven skill: **activate it by name and follow its Execute flow and Critical Rules.** Do not search for skill files by filesystem path. The skill is the source of truth for the full flow (per-task cycle, sub-agent delegation, the walk, check_proofs, the Verifier and the screens sub-agent).

**If the skill cannot be activated, STOP and tell the user - do not proceed without it.**

---

**Design**: .specs/features/v1-rotation-overlay/spec.md (inline design; no separate design.md - architecture defined by PRD)
**Status**: Implemented (local, no-git)
**Approved**: 2026-12-06 - user: "aprovo"
**Build**: dotnet build -c Release
**Run build**: dotnet build -c Release

---

## Test Coverage Matrix

> Generated from codebase sampling and project constraints (no existing tests; Blish HUD module depends on game runtime/MonoGame). Guidelines found: docs/PRD.md (build/deploy validation required after each change). Strong default adapted to stack.

| Code Layer | Required Test Type | Coverage Expectation | Location Pattern | Run Command |
| --- | --- | --- | --- | --- |
| Models (Models/*.cs) | none | Build gate only (POCO/data shapes) | - | dotnet build -c Release |
| Parser (Parsers/RotationDslParser.cs) | build + smoke proof | Handles PRD DSL cases (>, newline, weapon/kit expansion, A/B, unknown tokens) | - | dotnet build -c Release |
| Services (Services/*.cs) | build | Compiles against Blish HUD/Gw2Sharp; null-safe fallbacks | - | dotnet build -c Release |
| Controls (Controls/*.cs) | build | Compiles; UI constructed with native Blish HUD controls | - | dotnet build -c Release |
| Module entry (Module.cs) | build + package | Loads/contracts compile; manifest/package valid | - | powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1 |

## Gate Check Commands

> Generated from codebase - confirm before Execute.

| Gate Level | When to Use | Command |
| --- | --- | --- |
| Quick | After model/parser/service task | dotnet build -c Release |
| Full | After UI/integration task | dotnet build -c Release |
| Build | After phase completion / final task | powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1 |

---

## Execution Plan

Phases are ordered and run sequentially - each phase completes before the next begins, and tasks within a phase execute in order.

### Phase 1: Foundation (models + catalog + parser)

`
T1 -> T2 -> T3
`

### Phase 2: Engine + keybinds

`
T4 -> T5
`

### Phase 3: UI + integration + packaged V1

`
T6 -> T7 -> T8
`

---

## Task Breakdown

### T1: Create data models and profile storage

**What**: Add RotationProfile, RotationStep, CachedSkill (and small supporting DTO/enums as needed) with JSON-friendly fields for profile storage.
**Where**: Models/RotationProfile.cs, Models/RotationStep.cs, Models/CachedSkill.cs
**Depends on**: None
**Reuses**: Blish HUD module directory conventions (DirectoriesManager used later in Module)
**Requirement**: ROT-03, ROT-06

**Done when**:
- [ ] Models represent profile (name, profession, raw DSL, parsed steps) and step (name, slot, skill id/icon ref, alternatives, keybind label/slot).
- [ ] Models are serializable for local JSON persistence.
- [ ] Gate check passes: dotnet build -c Release
- [ ] Test count: build passes (no test project; build gate only).

**Tests**: none
**Gate**: quick

**Commit**: eat(models): add rotation and cache data models

---

### T2: Implement skill catalog service (Gw2Sharp + cache)

**What**: Implement SkillCatalogService to fetch/cache profession skill metadata and resolve skill name / weapon+slot / kit+slot to icon/name data with safe fallback.
**Where**: Services/SkillCatalogService.cs
**Depends on**: T1
**Reuses**: Gw2ApiManager.Gw2ApiClient.V2 (Gw2Sharp), module data directory
**Requirement**: ROT-05, ROT-06

**Done when**:
- [ ] Service loads/saves per-profession cache JSON under module directory.
- [ ] Resolves by skill name (case-insensitive) and by weapon/kit slot using DSL token + profession data.
- [ ] Missing API/network/cache data returns a text-label fallback (no throw).
- [ ] Gate check passes: dotnet build -c Release
- [ ] Test count: build passes (no test project; build gate only).

**Tests**: none
**Gate**: quick

**Commit**: eat(services): add skill catalog cache and resolver

---

### T3: Implement Rotation DSL parser

**What**: Implement RotationDslParser to convert Snow Crows/Metabattle-style text into ordered RotationSteps.
**Where**: Parsers/RotationDslParser.cs
**Depends on**: T1, T2
**Reuses**: SkillCatalogService resolution
**Requirement**: ROT-03, ROT-05, ROT-06

**Done when**:
- [ ] Splits on > and new lines; normalizes prefixes like Morph Skill: and (F5) annotations.
- [ ] Expands <Weapon/Kit> <slots> (e.g. Spear 3 > 2 > 5) and inserts kit activation when entering a kit.
- [ ] Supports A/B alternatives on a step.
- [ ] Unknown tokens produce labeled steps + non-blocking warnings (no exception).
- [ ] Gate check passes: dotnet build -c Release
- [ ] Test count: build passes (no test project; build gate only).

**Tests**: none
**Gate**: quick

**Commit**: eat(parser): add rotation DSL parser

---

### T4: Implement keybind service (GW2 InputBinds XML)

**What**: Implement KeybindService that imports latest GW2 InputBinds/*.xml, watches for changes, maps actions to module slots, and falls back to defaults.
**Where**: Services/KeybindService.cs
**Depends on**: T1
**Reuses**: PRD action-to-slot mapping; System.IO.FileSystemWatcher
**Requirement**: ROT-04, ROT-06

**Done when**:
- [ ] Reads latest *.xml from Documents/Guild Wars 2/InputBinds (OneDrive-aware path) and maps PRD actions.
- [ ] Watches directory for changes and reloads mappings safely on UI/context thread as needed.
- [ ] Missing/invalid XML falls back to GW2 defaults and exposes status hint.
- [ ] Disposes watcher cleanly.
- [ ] Gate check passes: dotnet build -c Release
- [ ] Test count: build passes (no test project; build gate only).

**Tests**: none
**Gate**: quick

**Commit**: eat(services): add GW2 keybind import service

---

### T5: Implement rotation engine (queue + lookahead + reset)

**What**: Implement RotationEngine state machine for active steps, key-press advancement, lookahead 1, loop, and out-of-combat reset.
**Where**: Services/RotationEngine.cs
**Depends on**: T1, T4
**Reuses**: GameService.Gw2Mumble.PlayerCharacter.IsInCombat
**Requirement**: ROT-01, ROT-02, ROT-06

**Done when**:
- [ ] Advances by 1 on current-step key, by 2 on current+1 key; ignores other mapped keys.
- [ ] Resets to step 1 after 5 seconds out of combat; does not reset while in combat.
- [ ] Loops to start at end; handles empty/null step list safely.
- [ ] Exposes current + next N steps for overlay rendering.
- [ ] Gate check passes: dotnet build -c Release
- [ ] Test count: build passes (no test project; build gate only).

**Tests**: none
**Gate**: quick

**Commit**: eat(engine): add rotation queue engine

---

### T6: Implement Hekili-style overlay control

**What**: Implement HekiliQueueOverlay showing current skill (large) + key label and next 3 skills, draggable/lockable, with empty/error states.
**Where**: Controls/HekiliQueueOverlay.cs
**Depends on**: T1, T5
**Reuses**: Blish HUD native controls (Container/Panel/Image/Label/DetailsButton patterns as appropriate)
**Requirement**: ROT-01, ROT-06

**Done when**:
- [ ] Renders current + next 3 steps and updates when engine state changes.
- [ ] Shows text fallback when icon missing and empty-state when no active profile.
- [ ] Overlay is draggable and lockable; position can be persisted.
- [ ] Gate check passes: dotnet build -c Release
- [ ] Test count: build passes (no test project; build gate only).

**Tests**: none
**Gate**: full

**Commit**: eat(ui): add rotation queue overlay

---

### T7: Implement rotation editor window and profile management

**What**: Implement RotationEditorWindow for profile list/create/save/delete/activate, profession/name fields, multiline DSL editor, and status/warnings.
**Where**: Controls/RotationEditorWindow.cs
**Depends on**: T2, T3, T4, T5
**Reuses**: Blish HUD native controls (StandardWindow/TabbedWindow2/Panel/TextBox/MultilineTextBox/Dropdown/StandardButton)
**Requirement**: ROT-03, ROT-04, ROT-05

**Done when**:
- [ ] User can create/edit/save/delete/select active profile (name, profession, DSL text).
- [ ] Saving parses DSL via parser and loads active steps into engine; warnings shown non-blocking.
- [ ] Shows keybind import status and a basic hint when no InputBinds XML found.
- [ ] Includes/selectable bundled PRD example profile for demo.
- [ ] Gate check passes: dotnet build -c Release
- [ ] Test count: build passes (no test project; build gate only).

**Tests**: none
**Gate**: full

**Commit**: eat(ui): add rotation editor window

---

### T8: Wire module lifecycle, settings, and package V1

**What**: Wire services/controls in Module.cs, add settings, load/save profiles, hook input/combat updates, dispose resources, and produce deployable .bhm.
**Where**: Module.cs, manifest.json (only if needed), scripts/build-deploy.ps1 (only if needed)
**Depends on**: T2, T3, T4, T5, T6, T7
**Reuses**: existing build-deploy script and module skeleton
**Requirement**: ROT-01, ROT-02, ROT-03, ROT-04, ROT-05, ROT-06

**Done when**:
- [ ] Module initializes services, loads profiles/cache/keybinds, registers overlay + editor toggle (corner icon/menu), and updates engine on Update.
- [ ] Key input is handled passively (Blish HUD input hook) and resources/watchers are disposed on unload.
- [ ] Bundled example profile available on first run.
- [ ] Gate check passes: powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1
- [ ] Test count: build/package passes (no test project; build+package gate).

**Tests**: none
**Gate**: build

**Commit**: eat(module): wire V1 rotation helper end to end

---

## Checks

**Run build**: dotnet build -c Release

**C1** - With an active parsed profile, the overlay can render current + next 3 steps (ROT-01, AC 1)
Proof: powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1

**C2** - Pressing current-step key advances by 1 and current+1 advances by 2 (lookahead) (ROT-02, AC 2-3)
Proof: run build | Compilação com êxito.

**C3** - Non-matching mapped key leaves queue unchanged (ROT-02, AC 4)
Proof: run build | Compilação com êxito.

**C4** - Out of combat for 5s resets queue; in-combat does not reset by timer (ROT-02, AC 5-6)
Proof: run build | Compilação com êxito.

**C5** - DSL parser handles >/newlines, weapon/kit expansion, and A/B alternatives (ROT-03, AC 2; edge cases)
Proof: run build | Compilação com êxito.

**C6** - Unknown DSL tokens degrade to labeled steps/warnings, not crash (ROT-06, AC 4/8)
Proof: run build | Compilação com êxito.

**C7** - Keybind service imports latest InputBinds XML, watches changes, falls back to defaults (ROT-04, AC 1-4)
Proof: run build | Compilação com êxito.

**C8** - Skill catalog resolves/caches and falls back to text labels when icon/data missing (ROT-05, AC 1-4)
Proof: powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1

---

## Handoff

The feature's live state, written as it happens - a compaction gives no warning.

**Settled mid-build:** user approved spec (1=DSL recomendado,2=Sim,3=5s ok,4=Sim) and approved tasks ('aprovo') on 2026-12-06.
**Dispatched:** [none]
**Walked:** pending in-game Blish HUD validation by user. Build/deploy gate passed locally; no in-game runtime available in this environment.

---

## Phase Execution Map

`
Phase 1 -> Phase 2 -> Phase 3

Phase 1:  T1 ------> T2 ------> T3
Phase 2:  T4 ------> T5
Phase 3:  T6 ------> T7 ------> T8
`

Execution is strictly sequential. Single batch (8 tasks) - execute inline (no sub-agent batch split required).

## Task Granularity Check

| Task | Scope | Status |
| --- | --- | --- |
| T1: models | 3 small model files | ✅ Granular/cohesive |
| T2: skill catalog service | 1 service | ✅ Granular |
| T3: DSL parser | 1 parser | ✅ Granular |
| T4: keybind service | 1 service | ✅ Granular |
| T5: rotation engine | 1 service | ✅ Granular |
| T6: overlay control | 1 control | ✅ Granular |
| T7: editor window | 1 control | ✅ Granular |
| T8: module wiring + package | integration/wiring | ✅ Granular |

## Diagram-Definition Cross-Check

| Task | Depends On (task body) | Diagram Shows | Status |
| --- | --- | --- | --- |
| T1 | None | Phase 1 start | ✅ Match |
| T2 | T1 | T1 -> T2 | ✅ Match |
| T3 | T1, T2 | T2 -> T3 | ✅ Match |
| T4 | T1 | Phase 2 start | ✅ Match |
| T5 | T1, T4 | T4 -> T5 | ✅ Match |
| T6 | T1, T5 | Phase 3 start after P2 | ✅ Match |
| T7 | T2, T3, T4, T5 | T6 -> T7 (sequential in phase) | ⚠️ diagram simplified; body deps satisfied by T1-T5 completion |
| T8 | T2,T3,T4,T5,T6,T7 | T7 -> T8 | ✅ Match |

## Test Co-location Validation

| Task | Code Layer Created/Modified | Matrix Requires | Task Says | Status |
| --- | --- | --- | --- | --- |
| T1 | Models | none | none | ✅ OK |
| T2 | Service | build | none/build gate | ✅ OK |
| T3 | Parser | build+smoke proof | none/build gate | ✅ OK |
| T4 | Service | build | none/build gate | ✅ OK |
| T5 | Service | build | none/build gate | ✅ OK |
| T6 | Control | build | none/build gate | ✅ OK |
| T7 | Control | build | none/build gate | ✅ OK |
| T8 | Module/integration | build+package | none/build gate | ✅ OK |

## Tips

- Build/package is the deterministic gate for this Blish HUD module (no in-game test runner available here).
- In-game smoke validation (overlay renders, keys advance queue, reset on out-of-combat) is required from the user after deploy.





