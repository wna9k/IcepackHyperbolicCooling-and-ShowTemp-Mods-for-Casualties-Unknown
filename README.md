# Icepack Hyperbolic Cooling + ShowTemp

Mods for **Casualties Unknown**. Starting with version 1.5.0, the project is split into two independent plugins: one changes the Ice Pack (`icepack`) mechanics, and the other shows the rate of body temperature change.

| File | Purpose |
|---|---|
| `dist/IcepackHyperbolicCooling.dll` | Changes the Ice Pack: gradual hyperbolic cooling and recharge |
| `dist/ShowTemp.dll` | Shows the body temperature change rate. Does not change `icepack` or temperature mechanics |

Both plugins can be installed together or separately.

## Features

### Icepack Hyperbolic Cooling (`IcepackHyperbolicCooling.dll`)

- **Hyperbolic Ice Pack cooling.** Instead of instantly lowering temperature by 1°C, the pack cools the body gradually over the full duration of the effect (`ChilledLimb` - 150 seconds, while the snowflake is visible on the body): stronger at the start and weaker toward the end. One use removes **2°C** in total.
- **Ice Pack recharge.** Recharge starts immediately after use, as soon as the charge drops below 100%, and lasts **15% longer** than vanilla (~128 seconds from zero, ~64 seconds from 50%).

### ShowTemp (`ShowTemp.dll`)

- **Temperature rate indicator.** In the health panel, below the body temperature (one line down), the current rate of change is shown in `°C/s`. Within ±0.1°C/s the indicator uses the normal greenish monitor color; faster cooling is shown in blue and faster heating in red.
- The plugin only displays the rate of temperature change and does not change `icepack` or cooling mechanics.

## Requirements

- Installed **Casualties Unknown** (PC version).
- **BepInEx 5** (tested on 5.4.23.3). `0Harmony.dll` is included in the BepInEx 5 core, so Harmony does not need to be downloaded separately.
- No additional libraries are required.

## Installation

1. Install BepInEx 5 into the game folder if it is not installed yet.
2. Copy the required DLL files from `dist/` into:

   ```
   <game folder>/BepInEx/plugins/
   ```

   - `IcepackHyperbolicCooling.dll` - hyperbolic Ice Pack cooling and recharge;
   - `ShowTemp.dll` - body temperature rate indicator.

3. Launch the game.

## Configuration

After the first launch, a separate config file is created for each plugin.

### Icepack Hyperbolic Cooling

```
BepInEx/config/com.multitool.icepack.hyperboliccooling.cfg
```

| Section | Setting | Default | Description |
|---|---|---:|---|
| `Cooling` | `TotalDegrees` | `2` | Total body temperature decrease per Ice Pack use, °C |
| `Cooling` | `HyperbolaShapeSeconds` | `15` | Hyperbola shape parameter, s: smaller - stronger cooling at the start, larger - smoother |
| `Cooling` | `RechargeDurationMultiplier` | `1.15` | How many times longer the recharge takes compared to vanilla (1.0 - same as original) |

### ShowTemp

```
BepInEx/config/com.multitool.showtemp.cfg
```

| Section | Setting | Default | Description |
|---|---|---:|---|
| `Indicator` | `ColorThresholdDegPerSec` | `0.1` | Indicator color change threshold, °C/s |

The indicator setting `ColorThresholdDegPerSec` from the shared 1.4.0 config has been moved to the `ShowTemp` config. If you changed its value, set it again in `com.multitool.showtemp.cfg`.

## Building from source

You will need:

- .NET SDK (the projects target `netstandard2.1`, tested on .NET SDK 10);
- the installed game with BepInEx 5.

The sources are split into two projects under `src/`:

- `src/IcepackHyperbolicCooling/` -> `IcepackHyperbolicCooling.dll`;
- `src/ShowTemp/` -> `ShowTemp.dll`.

Shared build properties (game paths, references to the game DLLs and BepInEx) are in `Directory.Build.props`. The `IcepackHyperbolicCooling.sln` solution builds both projects at once.

Specify the game path in one of these ways:

- edit the `GameDir` property in `Directory.Build.props`;
- pass it at build time:

  ```powershell
  dotnet build -c Release -p:GameDir="D:\SteamLibrary\steamapps\common\Casualties Unknown"
  ```

- set the `CASUALTIES_UNKNOWN_DIR` environment variable.

After building, both DLLs are copied to `dist/` automatically:

- `dist/IcepackHyperbolicCooling.dll`
- `dist/ShowTemp.dll`

## How it works

Each plugin uses its own Harmony patches.

### Icepack Hyperbolic Cooling

- `Item.SetupItems` (postfix) - replaces the Ice Pack's `useLimbAction`, zeroes vanilla `rotSpeed`, and applies its own recharge;
- `ChilledLimb.Update` (prefix/postfix) - each frame removes a portion of cooling from the body along the normalized hyperbolic curve;
- `Plugin.Update` - handles Ice Pack recharge.

### ShowTemp

- `WoundView.UpdateView` (postfix) - updates the rate indicator text and color next to the temperature;
- `Plugin.Update` - calculates the temperature change rate using a sliding window.

## Compatibility

The mods rely on methods and fields in the game's `Assembly-CSharp.dll`. After a game update, the patches may no longer find the required methods, in which case the mods will need to be rebuilt for the new version.

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## License

This project is distributed under the [MIT](LICENSE) license.

This is an unofficial fan mod and is not affiliated with the developers of Casualties Unknown.
