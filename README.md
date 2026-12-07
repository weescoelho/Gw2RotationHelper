# GW2 Rotation Helper

🇬🇧 English · 🇧🇷 [Português](README.pt-BR.md)

A Hekili-style rotation assistant for Guild Wars 2, built as a [Blish HUD](https://blishhud.com) module.

You write the skill sequence for each line of your rotation (the way community guides write them), and the module shows on screen which key to press now and what comes next. It advances the queue as you press keys, using your own keybinds.

![Overlay showing the current skill and the next ones](docs/images/overlay.png)

## What it does

- **On-screen queue:** shows the current step, highlighted with its icon and key, plus the next ones. It can be dragged and locked.
- **Swap warnings:** when the next skills are on another weapon, kit or shroud, an orange step tells you to switch, and the header announces it one step ahead.
- **Rotation by lines:** each line has a label and a sequence, for example `Spear 3 > 2 > 5`. Lines are played top to bottom and start over at the end.
- **Openers:** untick *Loop* on a line to have it play only at the start.
- **Your keybinds:** the module reads the keybind file that GW2 exports itself. It works whatever language the client uses, including mouse buttons and combinations such as `Ctrl+R`.
- **Paste from guide:** the *Paste from guide* button turns a guide's text into lines. Headings such as `Shroud Combo` become labels.
- **Manual fix:** if a step has the wrong key, click it and pick the slot. The choice applies to every occurrence of that step in the profile.
- **Automatic reset:** out of combat, the rotation returns to the start after a few seconds.

![Rotation editor](docs/images/editor.png)

## How to write a rotation

Write one step per bar position, in the order you press them:

| Written as | Means |
|---|---|
| `Spear 3 > 2 > 5` | Spear weapon, skills 3, 2 and 5 |
| `Flamethrower 2 > 3 > 5 > 4` | Equips the Flamethrower kit (if not already equipped), then skills 2, 3, 5 and 4 |
| `Shroud 3 > 2 > Exit Shroud` | Enters Shroud, uses skills 3 and 2, then exits |
| `Flux State > Evolve (F5)` | Skill names; `(F5)` states the key directly |
| `Demolish/Shred` | Either option advances the queue |
| `F2`, `U1`, `Heal`, `Elite`, `Swap`, `Dodge` | Slots by name |

A step with no known key shows in red in the editor and does not block the queue: the module moves past it when you press the key of the next step.

## Installation

1. Have [Blish HUD](https://blishhud.com) installed (version 1.2.0 or later).
2. Download `Gw2RotationHelper.bhm`.
3. Put it in Blish HUD's modules folder. By default:
   `Documents\Guild Wars 2\addons\blishhud\modules\`
4. Open or restart Blish HUD and enable the module under *Modules*.

### Game keybinds

So the module uses your keys, export your binds once in the game:

*Options > Control Options > Export*

The file is saved to `Documents\Guild Wars 2\InputBinds\`. The module reads it automatically and reloads when it changes. If no file is found, it uses GW2's default binds and says so in the editor.

## Usage

- **Click the module icon** (screen corner) to open the editor.
- **Right-click the same icon** for the menu: show/hide the overlay, lock it, restart the rotation.
- **Overlay size:** in Blish HUD's settings, *Overlay size (%)* goes from 50 to 150. Below 70% the overlay turns compact: icon with the key underneath, without the skill name (hover to see it).
- **Opacity and queue length:** *Opacity (%)* fades the box behind the skills, from 0 to 100 (icons and keys stay solid); *Next skills* shows 1 to 8 upcoming skills.
- In Blish HUD's settings you can set one key to restart the rotation and another to skip a step, in case you fall out of sync.

## Privacy and terms

The module only reads the exported keybind file and the character's combat state through MumbleLink, which Blish HUD provides. It does not send keys to the game, does not read game memory, and does not automate anything: it only shows on screen what your rotation calls for.

Skill names and icons come from the [public GW2 API](https://wiki.guildwars2.com/wiki/API:Main) and are kept in a local cache.

## Development

Requires the .NET SDK 8. The project targets `net48`.

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-deploy.ps1
```

The script runs the logic tests (`tests/`: parser, queue and keybind reader), builds, packages the `.bhm` into `dist\` and copies it to Blish HUD's modules folder. Blish HUD must be closed or have the module disabled, since the file stays locked while in use.

To run only the tests: `dotnet run --project tests`.

## License

To be decided.
