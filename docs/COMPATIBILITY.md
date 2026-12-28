# Wheel compatibility

FS25 RealFFB sends standard **DirectInput** force feedback, so it is built to work with most PC wheels. This page lists **what has actually been tested** and by whom. A wheel that has a profile in the app is not the same as a wheel someone has tested: those are listed separately at the end.

Last update: **v0.19.2** (28 Dec 2026). Sources: every GitHub issue and comment up to #23 (read again on 28 Dec), comments on KingMods, user logs and compatibility reports, earlier versions of this page and the app's built-in pairs.

**Summary:** 8 wheels confirmed on real hardware (Fanatec CSL DD, Logitech G920, G29, MOMO Racing, MOZA R5, R5 Pro, Simucube 2 Pro, Thrustmaster T128), force feedback reported working on 3 more (Logitech G27, MOZA R9 with the 0.19.1 fix, Thrustmaster T300 RS GT), 4 with open reports (Thrustmaster T248, T598, MOZA R12, CAMMUS C5).

**New in 0.19 for every wheel:** pedals are read from every axis Windows reports (some wheels' pedals were invisible before), each pedal can be inverted, the brake response can be set, and wheels whose peak torque is unknown are asked once instead of assuming 20 Nm.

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
| **CSL DD 8 Nm** (0EB7:0020) | ✅ Confirmed | ✅ | ✅ | ✅ | ➖ no clutch pedal on the test rig | ✅ (button 26 needed the built-in pair B26 → BUTTON_31) | ✅ | ✅ | 0.19.0, 6 Dec 2026 | OptimusZuka (author) |

Notes: the reference wheel for force feedback and for the bench measurements (Measure my wheel). Its built-in damping (NDP/NFR in the Fanatec menu) has a large effect on how fast the wheel returns to centre; see [FANATEC.md](FANATEC.md).

### Logitech

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **G920** (046D:C262) | ✅ Confirmed | ✅ | ✅ | ✅ | ✅ as a command (built-in pair A6 → HALF_AXIS_3) | ✅ | ✅ | ✅, incl. vehicle switching (TAB) | 0.18 test build, 1 Dec 2026 | **ByFe** |
| **G29** | ✅ Confirmed | ✅ | ✅ | ✅ | ➖ | ✅ every button (0.18.0) | ➖ | ✅ | 0.19.0, 11 Dec 2026 | TheNobunaga (FFB), andersfriedrich73-oss (buttons from 0.17, native input 0.18, performance profiling on 0.19.0) |
| **MOMO Racing** (046D:CA03) | ✅ Confirmed | ➖ | ✅ | ✅ separate gas and brake (**needs 0.19**: before, the pedals were not read) | ➖ | ➖ | ➖ | ➖ | 0.19 test build, 6 Dec 2026 | **Navigator64** (issue #14) |
| **G27** | 🟡 Partially tested | ✅ | ✅ | ➖ | ➖ | ➖ | ➖ | ⚪ not tested | before 0.17 | barbudo_nippon |

Notes: turn off the centering spring in Logitech G HUB (or Logitech Gaming Software for older wheels). If a pedal shows 100 % or 48 % without being pressed, update to 0.19 and click Detect for each pedal. On the G920, FS25's device file uses its own axis names; since 0.18 the app never takes pedal numbers from that file. Before, the brake could act as the clutch.

### Thrustmaster

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **T248** (Xbox/PC) | 🟠 Known issues | ➖ | ➖ | ➖ | ➖ | ⚠️ not working / mapped wrong (0.17.x); with the first native-input test build the wheel was not visible in FS25's settings during setup | ⚠️ | 🔧 not retested since the later fixes | 0.18 test build (first) | leonw0120-ux |
| **T300 RS GT** (044F:B66E) | 🔵 Reported working (known issues) | ✅ "overall it works great, finally can really feel the force" (set the peak torque: not published, 0.19 asks) | ✅ | ➖ | ➖ | ⚠️ bindings still wrong with another device connected (0.18.0) | ➖ | ⚠️ | 0.18.0, 4 Dec 2026 | Ramza87 (also: wheels stop responding with the front loader selected, log needed) |
| **T598** (Advanced Mode: shares 044F:B696 with the T248) | 🟠 Known issues | 🔧 choose "Thrustmaster T598" in Calibrate force (direct drive, 5 Nm); the wheel measurement works in 0.19.2 (confirmed by the owner); on this PC HidHide's own list is empty, so the wheel stayed visible to FS25 (🔧 0.19.2, to be confirmed) | ➖ | ➖ | ➖ | ➖ | ➖ | ➖ | 0.19.0, Dec 2026 | martintrucker67 (issue #17) |
| **T128** (shares 044F:B696 with the T248) | ✅ Confirmed | ✅ with the peak torque at 2 Nm (0.19 asks for it) | ✅ | ✅ | ➖ | ✅ | ➖ | ➖ | 0.18.0, 2 Dec 2026 | **guillouxcyril67-png** ("everything works normally"; if a black square appears bottom left, untick System → Manage HidHide automatically; GPS switched off by wheel movements: fixed in 0.19) |

### MOZA

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **R5** (346E:0004) | ✅ Confirmed (known issues) | ✅ (several owners; 🔧 0.19.1: no force after a stop or calibration, reported by KingofDaSouth82 on 0.19.0) | ✅ | ✅ (brake response option added in 0.19, as requested) | 🔧 fixed in 0.18 | ✅ mostly (0.18.0) | ⚠️ rim arrows not working (🔧 0.19.2, to be confirmed) | 🔧 | 0.19.0, 13 Dec 2026 | **Tarasovgg**, **dafke1305** ("ffb works just fine"), **buzzdrone8-hash** (works with Manage HidHide automatically unticked), Birchmachine, Easy-EZZ, KingofDaSouth82 |
| **R5 Pro** (346E:0004) | ✅ Confirmed | ✅ ("works 100 %"; 🔧 6 Nm really used only from 0.19.2, 5.5 Nm before) | ✅ | ✅ | ➖ | ➖ | ➖ | ➖ | 0.19.0, 11 Dec 2026 | **Muecke74**, **sim2reality** (on 0.19.0 only with computed torque; 🔧 0.19.1 should make the default mode work) |
| **R9** (346E:0002) | 🔵 Reported working (with the fix now in 0.19.1) | ✅ on the owner's self-built 0.19.0 with the same fix (effects reloaded after a stop); 0.19.1 not confirmed yet | ✅ | ➖ | ➖ | ✅ buttons read | ➖ | ➖ | 0.19.0 (patched), 16 Dec 2026 | **bricke1994** (issue #21, found the cause) |
| **R12** | 🟠 Known issues | ⚠️ "doesn't work", no details yet | ➖ | ➖ | ➖ | ➖ | ➖ | ➖ | 0.18.0, Dec 2026 | Morken Modding (KingMods comment; asked for a compatibility report) |
| **R3** | ⚪ Awaiting testing | ➖ | ➖ | ➖ | ➖ | ➖ | ➖ | ➖ | – | an owner commented on KingMods; no log yet |

### CAMMUS

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **C5** | 🟠 Known issues | ⚠️ no force feedback (detected, steering works) | ✅ | ➖ | ➖ | ➖ | ➖ | ➖ | 0.15.x | Bardanius, waiting for a log |

### Simucube

| Model | Status | Force feedback | Steering | Pedals | Clutch | Buttons | D-pad | Native input (0.18) | Last tested | Tester |
|---|---|---|---|---|---|---|---|---|---|---|
| **2 Pro** (25 Nm) | ✅ Confirmed (known issue) | ✅; ⚠️ the wheel turned hard when the GPS switched on (🔧 0.19.2: soft start and Follow strength, to be confirmed) | ✅ | ➖ | ➖ | ➖ | ➖ | ➖ | 0.19.1, Dec 2026 | **DerTaps** (issue #23) |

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
| Thrustmaster | T150, TMX, TX, T500 RS, T-GT, TS-XW, TS-PC, T818 | Peak torque not in the catalog: use Calibrate force. T150: PS3 switch position on PC. |
| MOZA | R16, R21 | Peak torque set from the model name. From 0.19.1 every MOZA base gets the after-stop fix. |
| Simucube | 2 Sport / Ultimate, 3 Sport / Pro / Ultimate | Keep True Drive's DirectInput effect sliders up, or use computed torque. |
| Simagic | Alpha / Mini / Ultimate, EVO / Sport / Pro | Set the peak torque. |
| Others | Asetek, VRS, other HID PID bases; PXN (experimental) | Recognised by name where possible. |

The data behind this list is `src/RealFFB/Devices/devices.ini`. The interface levels used before 0.18 are kept in [dev/COMPATIBILITY-MATRIX.md](dev/COMPATIBILITY-MATRIX.md).

## Help confirm your wheel

1. In the app: **Hardware → Test my wheel** and **Measure my wheel** (hands off).
2. Drive a few minutes. If a button or pedal does not work: **Buttons → Learn Buttons & Pedals**, then **Export report**.
3. **Hardware → Export compatibility report**, and attach both files to an [issue](https://github.com/OptimusZuka/FS25-RealFFB/issues).

Nothing is sent automatically; you choose what to share.
