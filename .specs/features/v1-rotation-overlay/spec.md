# V1 Rotation Overlay Specification

**Approved**: 2026-12-06 - user: "1. Segue o recomendado 2. Sim 3. Ok 4. Sim"

## Problem Statement

Guild Wars 2 players following structured PvE rotations (e.g. Snow Crows / Metabattle benchmarks) must mentally track the next skill in a long sequence while executing under combat pressure. Gw2RotationHelper is a Blish HUD module that shows a Hekili-style, event-driven rotation queue overlay and advances it from passive key-press input, so the player can see the current and upcoming skills without automation or memory reading.

## Goals

- [ ] A player can paste a Snow Crows/Metabattle-style rotation, select it as the active profile, and see the current skill plus the next 3 skills in an in-game overlay.
- [ ] The queue advances when the player presses the mapped key for the current (or next, lookahead 1) step and resets automatically after being out of combat for a configurable delay.
- [ ] Skill names/slot notation in the DSL resolve to official GW2 skill names and icons using cached /v2/skills data for the selected profession.

## Out of Scope

Explicitly excluded. Documented to prevent scope creep.

| Feature | Reason |
| --- | --- |
| Automated key sending / input simulation | Forbidden by ArenaNet ToS; module is visual/passive only |
| Reading game memory outside Blish HUD / MumbleLink / Gw2Sharp | ToS / platform constraint |
| ArcDPS / CBTS_ACTIVATION confirmation | V2 (PRD) |
| Auto-import rotation from dps.report | V2 (PRD) |
| Auto-switch profile on build template / character change | V2 (PRD); V1 uses manual profile selection |
| In-game rotation recorder (Golem) | V2 (PRD) |
| Cooldown/cast-time tracking (real-time APL like WoW Hekili) | GW2 does not expose cooldowns/buffs externally; V1 is an event-driven sequence |
| Condition-based / branching rotation logic | V1 DSL is a linear sequence with alternatives only |
| Full in-game keybind editor/rebinder | V1 imports GW2 InputBinds XML; manual override is a small convenience, not a rebinder |

---

## Assumptions & Open Questions

Every ambiguity is resolved or recorded here - nothing is left silently unclear.

| Assumption / decision | Chosen default | Rationale | Confirmed? |
| --- | --- | --- | --- |
| V1 profile selection | One active profile, selected manually from a list; profile stores name + profession + rotation text. No auto-switch. | PRD states auto-switch is V2; manual selection is the smallest useful V1. | y |
| V1 reference example | Ship a bundled example profile based on the PRD example text (editable) so the module is demonstrable out of the box. | User confirmed V1 should be working/demoable. | y |
| Weapon/kit skill resolution strategy | Resolve DSL weapon/kit slot tokens using the weapon/kit name written in the DSL (e.g. Spear 3 => weapon_type spear, slot Weapon_3; Flamethrower 2 => bundle Flamethrower, slot Weapon_2) looked up in cached profession skill data from Gw2Sharp (/v2/professions + /v2/skills). The profession comes from the active profile. | V1 has no equipped-weapon API; the DSL already carries weapon/kit names (Snow Crows format). This keeps resolution deterministic without extra UI. | n |
| Skill name matching | Case-insensitive match on skill name within the selected profession's skill catalog; leading/trailing whitespace and parenthesized annotations removed before match. Unknown names render as a text label (no icon) and still occupy a queue step. | Prevents a single unknown token from breaking the whole rotation. | y |
| Out-of-combat reset delay | 5 seconds after IsInCombat becomes false. Configurable later; constant/default for V1. | PRD requires "after X seconds"; 5s avoids reset during short combat drops. | n |
| Queue mismatch behavior | Only current step or current + 1 (lookahead 1) advances the queue. Any other mapped key press is ignored (queue stays put). | PRD specifies lookahead of 1; ignoring others avoids desync. | n |
| Keybind source | Auto-import latest *.xml from Documents/Guild Wars 2/InputBinds (OneDrive-aware path), watch for changes; fallback to GW2 defaults when none found. | PRD specifies this exactly. | n |
| Overlay defaults | Horizontal bar, semi-transparent dark background, draggable, lockable; shows current skill (large icon + key label) and next 3 (smaller). Position persisted. | Matches PRD "Hekili-style" and Blish HUD UI norms; no design capture provided. | y |
| Profile storage | JSON file under Blish HUD module directory (DirectoriesManager.GetFullDirectoryPath). | Standard Blish HUD module persistence location. | n |
| Network / API availability | Skill catalog fetch requires network on first load per profession; failures keep the last cache and show a friendly status message. | Module must remain usable after cache is built; offline/first-run is a real case. | y |

**Open questions:** none - resolved by user approval (2026-12-06): Q1 DSL-name-based resolution (recommended), Q2 lookahead current/current+1 only, Q3 5s out-of-combat reset, Q4 V1 acceptance = build+deploy+loads in Blish HUD+overlay+editor+keybind import+parse example+advance on key presses+reset (in-game validation by user).

---

## User Stories

### P1: Rotation queue overlay advances on key presses ⭐ MVP

**User Story**: As a GW2 player, I want to see my current and next rotation skills and have the queue advance when I press the matching key so that I can follow a benchmark rotation in-game.

**Why P1**: This is the core value of the module; without it nothing else matters.

**Acceptance Criteria** (each line is one EARS pattern):

1. WHEN the module is enabled and an active profile with parsed steps exists THEN the system SHALL display an overlay showing the current step (large icon/label + keybind) and the next 3 steps in order.
2. WHEN the player presses the key mapped to the current step THEN the system SHALL advance the queue by 1 step.
3. WHEN the player presses the key mapped to the step at current + 1 THEN the system SHALL advance the queue by 2 steps (lookahead skip).
4. WHEN the player presses a mapped key that does not match current or current + 1 THEN the system SHALL leave the queue position unchanged.
5. WHEN the player is out of combat for 5 seconds THEN the system SHALL reset the queue to the first step.
6. WHILE the player is in combat the system SHALL NOT reset the queue due to the out-of-combat timer.
7. IF no active profile is loaded THEN the system SHALL show an empty-state message in the overlay and SHALL NOT throw errors on input/combat events.
8. IF a step has no resolved icon THEN the system SHALL display the step name/slot label as text so the queue remains readable.

**Independent Test**: Load the bundled example profile, enable the module, and simulate/press mapped keys: current key advances once, next key skips ahead by one, unrelated key does nothing; toggling combat off for >5s resets to step 1.

---

### P2: Rotation profile editor (DSL) ⭐

**User Story**: As a GW2 player, I want to paste a rotation from a guide and save it as a named profile so that I can use my build's rotation without manual data entry.

**Why P2**: Without profile input the overlay has no usable data; it is MVP-adjacent but separable from the render/engine core.

**Acceptance Criteria**:

1. WHEN the user opens the rotation editor THEN the system SHALL show a profile list, a profession selector/name field, a multiline rotation text area, and save/delete actions.
2. WHEN the user saves a profile with valid DSL text THEN the system SHALL parse the text into rotation steps, persist the profile, and make it selectable as the active profile.
3. WHEN the user selects a profile as active THEN the system SHALL load its parsed steps into the rotation engine and reset the queue to step 1.
4. IF the DSL contains an unknown token THEN the system SHALL keep the token as a labeled step, surface a non-blocking parse warning, and SHALL NOT reject the whole profile.
5. WHEN the user edits and saves an active profile THEN the system SHALL reload the active queue from the updated steps.

**Independent Test**: Paste the PRD example DSL, save as "Amalgam Example", set active, and confirm the overlay shows the parsed sequence.

---

### P3: GW2 keybind auto-import

**User Story**: As a GW2 player, I want the module to read my GW2 keybinds automatically so that queue advancement matches the keys I actually press.

**Why P3**: Needed for real use; defaults allow basic testing but not personalized play.

**Acceptance Criteria**:

1. WHEN the module loads THEN the system SHALL read the most recently modified *.xml in Documents/Guild Wars 2/InputBinds and map supported actions to module slots.
2. WHEN an InputBinds XML file changes or is added THEN the system SHALL reload keybind mappings without restarting Blish HUD.
3. IF no InputBinds XML exists or parsing fails THEN the system SHALL use GW2 default keybinds and show a non-blocking status hint.
4. The system SHALL map WeaponSkill1-5, HealingSkill, UtilitySkill1-3, EliteSkill, ProfessionSkill1-5, SwapWeapons, and Dodge to module slots.

**Independent Test**: With no XML present defaults are used; with a valid XML the mapped key labels appear; replacing the XML updates mappings.

---

### P4: Skill catalog cache & icon resolution

**User Story**: As a GW2 player, I want rotation steps to show official skill icons so that I can recognize skills at a glance.

**Why P4**: Icons make the overlay usable at speed; text fallback keeps V1 functional.

**Acceptance Criteria**:

1. WHEN a profession profile is activated for the first time THEN the system SHALL fetch and cache profession skill metadata/icons needed for resolution.
2. WHEN the same profession is activated again THEN the system SHALL load skill metadata from local cache without requiring a full refetch.
3. IF the GW2 API is unavailable THEN the system SHALL use cached data when present and SHALL fall back to text labels when not.
4. WHEN resolving a DSL weapon token like Spear 3 THEN the system SHALL map it to the skill with matching profession weapon type and slot Weapon_3.

**Independent Test**: Activate a profession profile with cached data and confirm steps show names/icons; simulate missing cache/network and confirm text fallback.

---

## Edge Cases

- IF the rotation text is empty THEN the system SHALL save no active steps and show the overlay empty state.
- IF a DSL line contains A/B alternatives THEN the system SHALL accept either alternative key as a match for that step.
- IF a line uses Weapon 3 > 2 > 5 notation THEN the system SHALL expand it into sequential weapon-slot steps.
- IF a line uses a kit name followed by slot numbers THEN the system SHALL insert a kit-activate step when entering the kit and expand the following slot steps.
- WHEN the queue reaches the end of the rotation THEN the system SHALL restart at step 1 on the next valid advance (loop).
- IF the player is downed/defeated or out of combat (Mumble state) for the reset delay THEN the system SHALL reset to step 1.
- IF Blish HUD unloads the module while a FileSystemWatcher is active THEN the system SHALL dispose watchers/handlers without leaking subscriptions.
- WHEN the overlay is locked THEN the system SHALL ignore drag input and keep its position.

---

## Requirement Traceability

| Requirement ID | Story | Phase | Status |
| --- | --- | --- | --- |
| ROT-01 | P1: Queue overlay advances | Spec | Pending |
| ROT-02 | P1: Lookahead + reset | Spec | Pending |
| ROT-03 | P2: DSL editor/profile | Spec | Pending |
| ROT-04 | P3: Keybind auto-import | Spec | Pending |
| ROT-05 | P4: Skill catalog/icons | Spec | Pending |
| ROT-06 | P1/P2: Resilient fallback | Spec | Pending |

**Coverage:** 6 total, 0 mapped to tasks, 6 unmapped (planning stage).

---

## Differences from the source

None - the product matches the source. (User confirmed DSL-name-based weapon/kit resolution and the PRD-defined V1 scope/behavior.)

## Sources

- docs/PRD.md - product scope, DSL rules, architecture, keybind mapping, V1/V2 boundary (binding source of requirements for this feature)

---

## Success Criteria

- [ ] dotnet build -c Release passes and scripts/build-deploy.ps1 produces/deploys Gw2RotationHelper.bhm.
- [ ] Module loads in Blish HUD without errors and registers overlay + settings/editor entry points.
- [ ] A pasted PRD example rotation parses into a visible step queue.
- [ ] Pressing mapped keys advances the queue (current / lookahead+1) and out-of-combat resets it.
- [ ] Missing icons/API data degrade to text labels (no crash).


