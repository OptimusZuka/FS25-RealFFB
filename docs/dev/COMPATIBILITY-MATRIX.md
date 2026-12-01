# FS25 RealFFB – Compatibility matrix (interface levels)

> **Up-to-date, per-feature test results (v0.18.0): [docs/COMPATIBILITY.md](../COMPATIBILITY.md).** This page keeps the interface levels used up to 0.17.

FS25 RealFFB is created by **OptimusZuka**. This page lists what is known about each wheel family. It never claims more than has been proven.

## Levels

| Level | Meaning |
|---|---|
| **C – Confirmed** | Tested on real hardware with FS25 RealFFB. |
| **D – Documented** | The device's force feedback goes through a documented interface (DirectInput / USB HID PID) that the app implements, **but nobody has tested it with FS25 RealFFB yet**. |
| **T – Theoretical** | Should work in principle; no documentation was checked and it was never tested. |
| **E – Experimental** | Works in simulation or partially. Use with care and report results. |
| **N – Not supported** | Known not to work, or outside the project's scope. |
| **U – Unknown** | Not in the catalog. The app still tries it through its detected capabilities, with conservative forces. |

Rules:
- A device moves to **C** only after a real report (guided test + "works in FS25") from someone who owns it.
- Automated tests with simulated devices (`build\FfbTests.exe`) **never** count as a hardware test.
- Detecting a device is not the same as supporting its force feedback.

## Matrix (version 0.13.0)

| Device | Level | Interface | Notes |
|---|---|---|---|
| Fanatec CSL DD, 8 Nm Boost Kit (0EB7:0020) | **C** | DirectInput, condition effects | Author's hardware. |
| Fanatec Gran Turismo DD Pro (same ID 0EB7:0020) | D | DirectInput | Same USB ID as the CSL DD, never tested. |
| Fanatec Podium DD1 / DD2, ClubSport V2/V2.5, CSL Elite, CSR Elite | D | DirectInput | Fanatec documents FFB as standard DirectInput. |
| Fanatec ClubSport DD / DD+ | D / U | DirectInput | No USB ID in the catalog yet: works through capabilities, peak torque must be set. |
| Logitech G29 | **C** | DirectInput (Logitech driver) | Tested and confirmed working by TheNobunaga. G HUB centering spring must be off. |
| Logitech G27 | **C** | DirectInput (Logitech driver) | Tested and confirmed working by barbudo_nippon ([twitch.tv/barbudo_nippon](https://twitch.tv/barbudo_nippon)). G HUB centering spring must be off. |
| Logitech G920 (046D:C262) | **C** | DirectInput (Logitech driver) | Tested and confirmed working by **ByFe**: force feedback, all wheel buttons and the clutch used as a button, through the Input Router. His logs and device-file digging found the pedal numbering and the brake/clutch axis mix-up. Thank you! G HUB centering spring must be off. |
| Logitech G923, G25, Driving Force GT, PRO Racing Wheel | D | DirectInput (Logitech driver) | G HUB centering spring must be off. |
| Logitech TRUEFORCE | **N** | Proprietary SDK (partners only) | Standard FFB still works. |
| Thrustmaster T128, T150, TMX, T248, T300 RS, TX, T500 RS, T-GT, TS-XW, TS-PC, T818 | D | DirectInput (Thrustmaster driver) | Peak torque per model not in the catalog: calibrate. T150: PS3 switch position on PC. |
| MOZA R5 | **C** | DirectInput | Tested and confirmed working by Birchmachine. Identified by USB ID 346E:0004; peak torque 5.5 Nm set automatically and used as the hard ceiling (0.15). |
| MOZA R3, R9, R12, R16, R21 | D | DirectInput | Identified by the model token in the device name ("MOZA R9 ..."), naming not verified on hardware. Peak torque from mozaracing.com (3.9 / 9 / 12 / 16 / 21 Nm) set automatically and used as the hard ceiling. R21 Ultra: MOZA publishes 21 Nm sustained, peak not published. R5 Pro (6 Nm) is not in the catalogue: choose it in Calibrate force. |
| MOZA via MOZA Racing SDK | T | MOZA SDK | The SDK has FFB functions; licence and benefit not evaluated. Not implemented. |
| Simucube 2 Sport / Pro / Ultimate | D | DirectInput | True Drive "DirectInput effect fine tuning" sliders can mute spring/damper: keep them up or use computed torque. |
| Simagic Alpha / Alpha Mini / Alpha Ultimate (0483:0522), EVO / Sport / Pro (3670:0500-0502) | D | DirectInput (HID PID) | Set the peak torque. |
| Asetek, Cammus, VRS and other HID PID direct-drive bases | D / U | DirectInput (HID PID) | Recognised by name where possible. |
| PXN | E | DirectInput | Supported effects vary per model. |
| AccuForce | T | DirectInput | Discontinued, never tested. |
| **Computed-torque output mode** (any wheel) | **E** | DirectInput constant force | Validated only in simulation. Needs a real test on the CSL DD. |

## How to help

1. Open the app → **Hardware** → **Test my wheel** (6 short steps, low forces).
2. Drive in FS25 for a few minutes.
3. **Export compatibility report**. The report is anonymous. Fill in "works_in_FS25" and attach it to a GitHub issue.

The data behind this table is `src/RealFFB/Devices/devices.ini`.
