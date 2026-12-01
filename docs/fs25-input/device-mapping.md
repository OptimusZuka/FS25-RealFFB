# Physical inputs to FS25 names

| Input | Rule | Evidence |
|---|---|---|
| Buttons | FS25's device file (`inputDevicesManual` first, then `inputDevices`) maps `physical -> logical`; BUTTON_n = logical n-1 | [FS25-test] G920 |
| Buttons without a file entry | real numbering (button i = BUTTON_(i+1)), unless that number is taken in the file or claimed by a learned pair | [hyp], partly wrong: CSL DD B26 = BUTTON_31 |
| D-pad | BUTTON_17..20 = up, right, down, left | [FS25-test] G920 file + log ("FS25 sees BUTTON_18, the app sees P1"), CSL DD bindings |
| Pedals bound as buttons | **HALF_AXIS_n = FS25 axis 10+n = logical 9+n** (ACC 10 = HALF_AXIS_1, BRK 11 = HALF_AXIS_2, CLT 12 = HALF_AXIS_3) | [FS22-src] `Input.addHalfAxisDefine`, confirmed by ByFe's file |
| Pedal value | half axis = (1 - raw) / 2: 0 released, 1 pressed | [FS22-src] |
| Axis names in the device file ("X", "Y", "Z", "RZ", "SLIDER") | **are FS25's names, not DirectInput's.** On a G920 the file says clutch = RZ; in Windows RZ is the brake and the clutch is the slider (A6). The app does not use the file for pedals. | [FS25-test] ByFe |
| `axisMapping` vs `separateAxisMapping` | two layouts (combined Y for ACC+BRK, or separate axes); `triggersSeparateAxes="true"` on BRK | [FS25-test] file, meaning [unknown] |
| Wheels with two HID collections | the CSL DD shows up to FS25 as two devices with the same VID:PID | [FS25-test] |
| Phantom inputs | the CSL DD always reports BUTTON_121 pressed | [FS25-test] |
| Mac-only files | the CSL DD manual file had `backends="macosXSdl"`, yet some of its buttons matched Windows | [FS25-test], [unknown] why |

**Learning** (setup mode, wheel visible): the mod reads `getInputButton`/`getInputAxis` (read-only), and the app
compares with the physical input.

- A pair is learned only when exactly one physical input and one FS25 name are pressed, in **two separate presses**.
- Pedals only pair with HALF_AXIS, buttons with BUTTON.
- Anything held for 40 observations in a row is ignored (phantoms, pedals with a misread rest position).
- Pairs seen on real hardware ship in `ButtonLearner.KnownPairs`.

Still open [unknown]: identifying wheel variants beyond VID:PID (EnumObjects / HID usage), and compatibility modes that
change the PID (G920 Xbox C261 / HID C262). No pairs are invented for untested wheels.
