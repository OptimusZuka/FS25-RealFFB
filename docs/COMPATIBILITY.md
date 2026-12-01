# Wheel compatibility

FS25 RealFFB sends standard **DirectInput** force feedback, so it is built to work with most PC wheels. This page lists **what has actually been tested** and by whom. A wheel that has a profile in the app is not the same as a wheel someone has tested: those are listed separately at the end.

Last update: **v0.18.0** (1 Dec 2026). Sources: GitHub issues #2 to #10, user logs, earlier versions of this page and the app's built-in pairs.

## Status

| Status | Meaning |
|---|---|
| ✅ **Confirmed working** | Tested on real hardware with FS25 RealFFB, and the main features work. |
| 🟡 **Partially tested** | Force feedback confirmed. Other parts (buttons, pedals, native input) not tested yet. |
| 🔵 **Reported working** | A user reported it works, with no detailed test. |
| 🟠 **Known issues** | A user reported a problem. The fix may be in this version but has not been confirmed on that wheel. |
| ⚪ **Awaiting testing** | Nobody has sent a test or a log yet. |

In the tables: ✅ works · ⚠️ problem reported · 🔧 fix included, waiting for confirmation · ➖ not reported.

## Tested wheels

### Fanatec

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **CSL DD 8 Nm** (0EB7:0020) | ✅ Confirmed | ✅ | ✅ | ✅ | ➖ no clutch pedal on the test rig | ✅ (button 26 needed the built-in pair B26 → BUTTON_31) | ✅ | ✅ | 0.18 test builds, 1 Dec 2026 | OptimusZuka (author) |

Notes: the reference wheel for force feedback and for the bench measurements (Measure my wheel). Its built-in damping (NDP/NFR in the Fanatec menu) has a large effect on how fast the wheel returns to centre; see [FANATEC.md](FANATEC.md).

### Logitech

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **G920** (046D:C262) | ✅ Confirmed | ✅ | ✅ | ✅ | ✅ as a command (built-in pair A6 → HALF_AXIS_3) | ✅ | ✅ | ✅, incl. vehicle switching (TAB) | 0.18 test build, 1 Dec 2026 | **ByFe** |
| **G29** | 🟡 Partially tested | ✅ | ✅ | ➖ | ➖ | ✅ through keyboard keys (0.17.0/0.17.1) | ➖ | ⚪ not tested | 0.17.1 | TheNobunaga (FFB), andersfriedrich73-oss (buttons) |
| **G27** | 🟡 Partially tested | ✅ | ✅ | ➖ | ➖ | ➖ | ➖ | ⚪ not tested | before 0.17 | barbudo_nippon |

Notes: turn off the centering spring in Logitech G HUB. On the G920, FS25's device file uses its own axis names; since 0.18 the app never takes pedal numbers from that file. Before, the brake could act as the clutch.

### Thrustmaster

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **T248** (Xbox/PC) | 🟠 Known issues | ➖ | ➖ | ➖ | ➖ | ⚠️ not working / mapped wrong (0.17.x); with the first native-input test build the wheel was not visible in FS25's settings during setup | ⚠️ | 🔧 not retested since the later fixes | 0.18 test build (first) | leonw0120-ux |
| **T300 RS GT** | 🟠 Known issues | ➖ | ➖ | ➖ | ➖ | ⚠️ bindings not recognised (0.17.x, with several other USB devices connected) | ➖ | 🔧 not tested | 0.17.x | Ramza87 |

### MOZA

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **R5** (346E:0004) | 🟠 Known issues | ✅ (fixed in 0.15: HidHide was not set up for non-Fanatec/Logitech wheels) | ✅ | ✅ | 🔧 the app read it but the game did not get it: fixed in 0.18 | ⚠️ not working (0.17.x) | ➖ | 🔧 not tested | 0.17.x | Birchmachine, Easy-EZZ, Tarasovgg, dafke1305 |
| **R3** | ⚪ Awaiting testing | ➖ | ➖ | ➖ | ➖ | ➖ | ➖ | ➖ | – | an owner commented on KingMods; no log yet |

### CAMMUS

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **C5** | 🟠 Known issues | ⚠️ no force feedback (detected, steering works) | ✅ | ➖ | ➖ | ➖ | ➖ | ➖ | 0.15.x | Bardanius, waiting for a log |

### Game editions

| Edition | Status | Notes |
|---|---|---|
| Steam | ✅ | All the tests above. |
| Microsoft Store / Xbox app / PC Game Pass | 🔵 Reported working | Supported since 0.15.2 (issue #3, CapsIsCapin09). |
| GIANTS eShop | 🔵 Reported working | Installer support from 0.18 (issue #7, AndyBCoast: "it works"). |
| Epic Games | ⚪ Awaiting testing | Installer support from 0.18. |

## Wheels with a profile, not tested yet

These use a documented DirectInput interface that the app implements, but **nobody has tested them with FS25 RealFFB**:

| Brand | Models | Notes |
|---|---|---|
| Fanatec | GT DD Pro (same USB ID as the CSL DD), Podium DD1/DD2, ClubSport V2/V2.5, CSL Elite, CSR Elite, ClubSport DD/DD+ | Standard DirectInput. ClubSport DD: set the peak torque. |
| Logitech | G923, G25, Driving Force GT, PRO Racing Wheel | Turn off the G HUB centering spring. TRUEFORCE is not supported (proprietary SDK); normal force feedback works. |
| Thrustmaster | T128, T150, TMX, T300 RS, TX, T500 RS, T-GT, TS-XW, TS-PC, T818 | Peak torque not in the catalog: use Calibrate force. T150: PS3 switch position on PC. |
| MOZA | R9, R12, R16, R21 | Peak torque set from the model name. R5 Pro: choose it in Calibrate force. |
| Simucube | 2 Sport / Pro / Ultimate | Keep True Drive's DirectInput effect sliders up, or use computed torque. |
| Simagic | Alpha / Mini / Ultimate, EVO / Sport / Pro | Set the peak torque. |
| Others | Asetek, VRS, other HID PID bases; PXN (experimental) | Recognised by name where possible. |

The data behind this list is `src/RealFFB/Devices/devices.ini`. The interface levels used before 0.18 are kept in [dev/COMPATIBILITY-MATRIX.md](dev/COMPATIBILITY-MATRIX.md).

## Help confirm your wheel

1. In the app: **Hardware → Test my wheel** and **Measure my wheel** (hands off).
2. Drive a few minutes. If a button or pedal does not work: **Buttons → Learn Buttons & Pedals**, then **Export report**.
3. **Hardware → Export compatibility report**, and attach both files to an [issue](https://github.com/OptimusZuka/FS25-RealFFB/issues).

Nothing is sent automatically; you choose what to share.
