# Nuclear Option Switch Sync (NOSS)

**NOSS** is a client-side BepInEx 5 plugin for **Nuclear Option** that adds Elite Dangerous-style **Toggle / Hold / Hold (Inv) / Chord** behavior modes and dual controller binding slots directly into the game's native **Settings > Controls** menu.

Designed for HOTAS setups (such as the Thrustmaster Warthog), NOSS eliminates the need for external virtual joystick or key-mapping software by allowing physical 2-position and 3-position switches to stay permanently synchronized with aircraft systems, even across delayed animations like landing gear extension/retraction.

---

## Features

- **Native `Mode` Column in Settings > Controls:** Click the mode button next to supported actions to cycle between:
  - **`Toggle`**: Standard momentary pushbutton behaviour, the default for most vanilla Nuclear Option key bindings.
  - **`Hold`**: 2-way switch mode - Switch **ON** (pressed) activates the system; Switch **OFF** (released) deactivates it.
  - **`Hold (Inv)`**: Inverted 2-way switch mode - Switch **ON** (pressed) deactivates the system; Switch **OFF** (released) activates it (ideal for landing gear levers where UP = Retract and DOWN = Deploy).
  - **`Chord`**: Dual-switch safety mode - requires **at least two** bound controller buttons to be held simultaneously before triggering (ideal for guarding **Eject** behind two switches).
- **Dual Controller Binding Slots:** Expands the native Controller column to **2 side-by-side slots** for every action in the game.
- **Separated `Flight Assist` & `Auto-Hover` Actions:** Splits Nuclear Option's combined tap/hold `Flight Assist` bind into dedicated **`Flight Assist (NOSS)`** and **`Auto-Hover (NOSS)`** actions so each can use independent `Toggle` or `Hold` switch modes.
- **Delayed-Transition State Polling & Multiplayer Rate-Limit Safety:** Continuously polls aircraft state across long animations (such as landing gear) until locked in the requested position, with built-in `0.25s` RPC cooldowns for multiplayer server compatibility.
- **Latching Support for Native Hold Controls:** Allows **`Apply Brakes`** and **`Axis Modifier`** (default `Hold`) to be switched to **`Toggle`** or **`Chord`** so a single press latches wheel brakes or persistent VTOL/custom throttle axis control on and off.

| ![Before Mod](.github/assets/vanilla_controls_menu.png?raw=true) | ![After Mod](.github/assets/modded_controls_menu.png?raw=true) |
| :--------------------------------------------------------------: | :------------------------------------------------------------: |
|                **Before:** Default controls menu                 |                **After:** Modded controls menu                 |

---

## Supported Switch-Mode Actions

- **Landing Gear** (`Gear`)
- **Radar** (`Radar`)
- **Night Vision** (`Night Vis`)
- **Engine Ignition** (`Toggle Engine`)
- **Navigation Lights** (`Nav Lights`)
- **Link Guns** (`Link Guns`)
- **Turret Control** (`Turret Control`)
- **Apply Brakes** (`Brake` - defaults to `Hold`; supports `Toggle` / `Chord` parking-brake latching)
- **Axis Modifier** (`Axis Modifier` - defaults to `Hold`; supports `Toggle` / `Chord` persistent latching)
- **Flight Assist** (`Flight Assist (NOSS)`)
- **Auto-Hover** (`Auto-Hover (NOSS)`)
- **Eject** (`Eject` - intended for `Chord` dual-switch safety; avoid `Hold` modes to prevent immediate ejection)

---

## Installation

### Option 1: Nuclear Option Mod Manager (NOMM) _(Recommended)_

1. Download and open [NOMM](https://github.com/Combat787/NOMM).
2. Search for **Nuclear Option Switch Sync (NOSS)** and click **Install**.

_Note: [Pull request](https://github.com/KopterBuzz/NOMNOM/pull/783) pending..._

### Option 2: Manual Installation (BepInEx 5)

1. Install **BepInEx 5 (x64)** into your `Nuclear Option` root directory (`BepInEx_win_x64_5.4.x.x.zip`).
2. Run the game once to generate `BepInEx\config\BepInEx.cfg`, open it, and set:
   ```ini
   [Chainloader]
   HideManagerGameObject = true
   ```
3. Download `NOSS.dll` from the [Releases](../../releases) page and place it into:
   ```text
   Nuclear Option\BepInEx\plugins\NOSS.dll
   ```

---

## Usage

1. Launch **Nuclear Option** and open **Settings > Controls > Game**.
2. Bind your HOTAS switches into either **Controller** column slot.
3. Click the button in the **Mode** column on the right side of the row to select **`Toggle`**, **`Hold`**, **`Hold (Inv)`**, or **`Chord`**.
4. Click **Done** to save. Your mode selections are saved automatically to `BepInEx\config\com.noss.nuclearoption.cfg`.

---

## Building from Source

1. Install the [.NET SDK](https://microsoft.com).
2. Clone this repository and create a `Directory.Build.props` file in the project root pointing to your Nuclear Option installation (if installed outside the default `C:\Program Files (x86)\...` Steam path):
   ```xml
   <Project>
     <PropertyGroup>
       <GameDir>D:\SteamLibrary\steamapps\common\Nuclear Option</GameDir>
     </PropertyGroup>
   </Project>
   ```
3. Build the Release binary:
   ```powershell
   dotnet build NOSS.csproj -c Release
   ```

---

## AI Assistance Declaration

This mod's C# codebase and documentation were created with substantial assistance from generative AI.

## License

Licensed under the [MIT License](LICENSE).
