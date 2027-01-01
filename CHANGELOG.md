# Changelog

## 1.5.0
- Split the mod into two independent plugins:
  - `IcepackHyperbolicCooling.dll` (version 1.5.0) - hyperbolic Ice Pack cooling and recharge (`SetupItemsPatch`, `ChilledLimbUpdatePatch`);
  - `ShowTemp.dll` (version 1.5.0) - body temperature change rate indicator (`WoundViewRateIndicatorPatch`), does not change `icepack` or temperature mechanics.
- Split the source code into the `src/IcepackHyperbolicCooling` and `src/ShowTemp` projects, moved shared build properties to `Directory.Build.props`, and added the `IcepackHyperbolicCooling.sln` solution.
- Moved the indicator setting `ColorThresholdDegPerSec` to the `com.multitool.showtemp.cfg` config (section `Indicator`).

## 1.4.0
- Reduced total Ice Pack cooling from 3°C to 2°C.
- Reduced the recharge duration multiplier from 1.25 to 1.15.

## 1.3.0
- Moved Ice Pack recharge into the mod: it starts immediately after use when the charge is below 100%.
- Increased recharge duration relative to vanilla (the multiplier is configurable).

## 1.2.0
- Moved the temperature change rate indicator below the body temperature.
- Default color is the monitor text color.

## 1.1.0
- Added a body temperature change rate indicator next to the temperature.
- Color coding: green/normal within ±0.1°C/s, blue for fast cooling, red for fast heating.

## 1.0.0
- First version: hyperbolic Ice Pack cooling for 3°C over 150 seconds instead of instant -1°C.
