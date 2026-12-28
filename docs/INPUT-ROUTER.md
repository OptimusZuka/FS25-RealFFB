# Input Router (0.18): wheel buttons through FS25's own controls

Status: **part of RealFFB since v0.18.0, on by default** (Buttons → *Use FS25's own controls (recommended)*). Validated in game on a Fanatec CSL DD (author) and a Logitech G920 (ByFe), 30 Nov - 1 Dec 2026.
The keyboard path (SendInput) is the automatic fallback when the mod does not answer. User guide: [BUTTONS.md](BUTTONS.md).

> The sections below are the development record (tests, findings, research), kept as written at the time.

## Why

HidHide hides the wheel from FS25. Without that, the game takes over the force feedback. Hiding it also means FS25
cannot read the wheel's buttons. Up to 0.17 the app pressed the keyboard key of each button's action. User reports
show where that breaks:

| Report | Cause in the keyboard path |
|---|---|
| G920 (ByFe): exit vehicle, then the player jumps; menu + debug overlay at once | One button has different actions in different situations (cab or on foot). The game picks by context; the app cannot, so it pressed both keys. |
| G920: SWITCH_VEHICLE (BUTTON_18) / SWITCH_VEHICLE_BACK (BUTTON_20) do nothing | Not in FS25's device file for the wheel, so the app gave up on them. Their keys (Tab, Shift+Tab) were never the issue. |
| G920: X is button 3 in Windows but BUTTON_1 in FS25 | FS25 renumbers known wheels (inputDevices files). Fixed in 0.17.2 for the buttons in the file. |
| T248 (leonw0120-ux): buttons only with "translate other controllers" | Bindings saved under the wheel's DirectInput ID (0.17.2 test build moves them). A second possibility is in the research below. |

## The idea

The game has already loaded the player's bindings for the hidden wheel. It just never receives that device's input.
The router gives that input to the game's own objects, so the game keeps its own rules: contexts, active and
inactive events, and down, up and held triggers.

```
wheel (hidden) --DirectInput--> app --FS25 names ("BUTTON_3")--> modSettings/FS25_RealFFB_buttons.xml
      --> mod (RealFFBInputRouter.lua): copy of the wheel's own Binding objects, Binding:updateInput(...)
      --> only the CURRENT context's action events (g_inputBinding.actionEvents), only if isActive
      --> InputEvent:notifyInput(binding): the game's own trigger rules and callback arguments
```

Steering, throttle, brake and clutch are excluded by action name and keep using the existing bridge. Full axes are
never routed.

## Research: what is known, and how

FS25's input scripts are packed in `dataS.gar`. They are blank in the GIANTS Studio reference copy
(`Achimobil/FS25_GiantsStudioReferences` has signatures only). So the evidence comes in four levels.

**Confirmed for FS25, by the reference signatures:**

- `InputBinding:registerActionEvent(actionName, targetObject, eventCallback, triggerUp, triggerDown, triggerAlways, startActive, callbackState, disableConflictingBindings, reportAnyDeviceCollision)`
- `InputBinding.nameActions`

**Confirmed for FS25, by mods that read the same fields** (`FS25_ADFlyoverEditor`, `FS25_Personnel_Management`,
`FS25_RealisticWeather`):

- `g_inputBinding.currentContextName`, `g_inputBinding:getContextName()`
- `g_inputBinding.contexts[name].actionEvents[action]`, a list of events
- `g_inputBinding.events`
- event fields `isActive`, `callback`, `actionName`, `id`

These mods guard every access. They also note that the field names may differ between builds (for example `isActive`
or `active`).

**Confirmed for FS22 by its script sources** (community copy of the GIANTS documentation, `KITT3000/FS22_LUADOC`).
For FS25 these are **hypotheses**, because the field names match what the mods above see:

- `InputEvent` fields: `actionName, targetObject, callback, triggerUp, triggerDown, triggerAlways, callbackState, orderValue, isActive, hasFrameTriggered`.
- `InputEvent:notifyInput(binding)` applies the trigger rules. It calls
  `callback(target, actionName, inputValue, callbackState, isAnalog, isMouse, deviceCategory, binding)`.
- `Binding:updateInput(value, allInputActive)` computes `isDown` (press edge), `isUp` (release edge) and
  `isPressed`. The threshold is `Binding.PRESSED_MAGNITUDE_THRESHOLD` = 0.1.
- `InputBinding:updateInput()` works each frame:
  - it walks `eventOrder`, the active events of the current context sorted by `orderValue`;
  - it picks the strongest binding of each event and calls `event:notifyInput`;
  - it stops when `needUpdateAbort` is set, which happens when the events changed;
  - at the end of the frame it calls `frameReset()` on every active event.
- `setContext()` swaps `self.actionEvents` to the new context's table and neutralizes continuous bindings.
- Inputs are read from the engine with `getInputButton(buttonId, internalDeviceId)` and `getInputAxis`. These are
  engine functions, so no external input can be injected **before** the binding resolution. The router therefore
  works one level higher, on the game's own Binding and Event objects. That is the closest point to the native path
  that a mod can reach.
- Combination shadowing: when a binding is active, its subsets on the same device are shadowed.
- **Missing devices:** bindings of a device that is not connected stay in the action list, with that `deviceId`
  (`missingDevices`). On loading, `resolveBindingDevices()` can **move** them to another connected device with the
  same name, or failing that, the same **category**.

  This hypothesis may explain the T248 report: with the T248 hidden, its bindings may have been moved to one of his
  FarmSticks. The router's inspection mode logs which controllers own bindings, which shows whether that happened.

**Needs validation inside FS25:**

1. That the FS22 fields above exist with the same names in FS25. The router checks the types and switches itself off
   (status -3) if they are missing.
2. That the hidden wheel's bindings are still in `g_inputBinding.actions[*].bindings` with its `deviceId`, and were
   not moved to another device (see above).
3. That `Binding:clone()` exists. If it does not, the router uses its own copy with the same `updateInput` rules.
4. That calling `event:notifyInput` from a mod update behaves like the native call, and whether it runs before or
   after `InputBinding:update` in the frame. `hasFrameTriggered` is reset by the game at the end of its frame. Either
   order is safe: at worst, the keyboard binding of the same event waits one frame.
5. Menus and GUI: whether menu navigation runs through action events of a GUI context; whether the mod's update runs
   while menus or the pause screen are open; and the main menu before a game is loaded. The mod does not run there,
   so the app uses the keyboard path. **Menu support is not claimed.**
6. Multiplayer: the router calls the same callbacks the game calls on the client, so server events are sent the same
   way. It never runs on a dedicated server. The mod already declares `multiplayer supported="true"`.
7. The D-pad names FS25 uses on wheels without a device file (Fanatec, T248). The learning described below finds them.

## In-game findings (30 Nov 2026, Fanatec CSL DD, Windows)

- The structures exist as in FS22: `currentContextName`, `contexts`, `actionEvents`, `actions[*].bindings`,
  `deviceIdToInternal`, `Binding.clone`, `InputEvent.notifyInput`, the same event fields, and threshold 0.1. The
  hidden wheel's bindings stay in the action list with its deviceId.
- **FS25's Binding uses other field names**: `isDownFlank`/`isUpFlank` (not `isDown`/`isUp`), plus its own
  per-context guard (`recievedDownFlankInCurrentContext`, `enteredNewContextThisFrame`). `Binding:updateInput` on a
  copy gave no press edge, so the router sets these fields itself. If `notifyInput` still ignores an input, the
  router calls the event callback directly, once per edge, with the same arguments. That happened for ENTER and
  SWITCH_VEHICLE.
- Results:
  - **Through the game, no keys:** SWITCH_IMPLEMENT, LOWER_IMPLEMENT, ENTER (exit with the button held: no jump),
    SWITCH_VEHICLE, AXIS_LOOK_* on the D-pad, HONK (held).
  - On the D-pad left, three bindings shared one button (look, pick colour, switch vehicle). Only the one active in
    the current context ran.
  - INTERACT in the cab: no active event, so correctly nothing happened.
- The mod keeps running in menus (contexts MENU, MENU_MAP_OVERVIEW were seen).
- **The wheel is two FS25 devices** (two HID collections, Col01/Col02, same VID:PID). Learning reads all of them.
- **FS25 always reports BUTTON_121 pressed** on this wheel. The learner ignores names that are pressed while no
  physical button is.
- **The device file can be wrong.** The player's `inputDevicesManual\FanatecCslDD.xml` says physical 26 = BUTTON_27,
  but the game reports BUTTON_31 for that button. Learning gives the truth. Known pairs ship with the app
  (`ButtonLearner.KnownPairs`).

## Device numbering (G920, T248 and any other wheel)

For each physical input (button `B<n>`, D-pad direction `P<d>`, pedal `A<n>`), the app picks the FS25 name in this order:

1. **Learned from the game itself.** In setup mode the wheel is visible to FS25, and the mod reports which FS25
   buttons the game sees pressed (`getInputButton`, read only). The app knows the physical button, so pressing buttons
   one by one in the controls menu teaches it the real numbering of that wheel. This is automatic, needs no extra
   step, and is saved per VID:PID in `RealFFB_buttonmap_VVVV_PPPP.txt`. A pair is only learned when exactly one
   button is pressed and it is seen twice.
2. **FS25's device file** for the wheel (`inputDevicesManual`, then `inputDevices`).
3. **Real numbering** (button 0 = BUTTON_1), which is what FS25 does for wheels without a file. It is never used for a
   number that the file gives to another input. The D-pad has no default name.

ByFe's BUTTON_18 and BUTTON_20 are not in FS25's current device file for the G920: that file has no D-pad (`DP-...`)
entries, so learning or the built-in pairs resolve them. The G920 fixture in our tests has such entries only to test the
parser. The MOZA R5 file does have them, with the real button numbers (4-7): both are accepted from 0.19.2.

## Safety rules in the code

- **One path at a time for the hidden wheel.** When the mod reports routed bindings (status > 0), the keyboard path
  for the hidden wheel goes quiet. It returns when the mod stops answering. The switch only happens while no wheel
  button is pressed. Other controllers are never touched.
- **Wheel visible to FS25** (setup mode, or FS25 still holds the wheel): the router does nothing (status -2), because
  the game reads the wheel itself.
- **Context capture.** A press that started in one context never fires anything in another one. Candidate events are
  resolved before any callback runs. If a callback changes the context, the rest of that frame is dropped and the
  held buttons are captured until released.
- An **inactive event is never activated or called**. An event removed during the frame, or one whose target is being
  deleted, is skipped.
- **Watchdog.** If the app is silent for more than 500 ms, everything is released, as if the buttons were let go. When
  the app comes back, the transitions already in the file are treated as history and never replayed.
- **Quick taps.** The app keeps the last 16 transitions with a sequence number, so a press and release between two
  reads still gives the game one press edge and one release edge. Duplicates and old transitions are ignored.
- The player's bindings are **never written**: not in `inputBinding.xml`, and not in the game's Binding objects (the
  router works on copies).

## Tests

- `tests/lua/router_test.lua` (run by `build.bat` through Python and `lupa`) uses stand-ins with the documented
  behaviour. It covers: which bindings are routed; press, hold and release; exit vehicle without a jump; inactive and
  removed events; quick taps; duplicates; lost connection and reconnect; combinations; wheel visible; disabled;
  missing API; no `Binding:clone`.
- `tests/Ffb/FfbTests.cs` → `InputRouterTest`: name resolution (real numbering, G920 file, learned pairs), the D-pad
  diagonal as two directions, pedals, learning rules, the bridge format, and the router being off by default.
- These prove the router's own logic. **They do not prove that FS25 behaves like the stand-ins.** That needs the
  in-game test below.

## Installing the experimental build

1. Download the zip from the GitHub Actions run of this branch. Under *Artifacts* there is `FS25_RealFFB-<commit>`;
   you need to be logged in on a PC browser.
2. Run the installer inside it, over your current version. Settings, button bindings and `inputBinding.xml` are kept.
   The installer also copies the new mod, which now contains `RealFFBInputRouter.lua`.
3. In the app, open the **Buttons** page and tick **"Experimental: wheel buttons through FS25's own controls"**.

## In-game test (with your current bindings, nothing re-assigned)

Run each step with the router on. For each step, note what the app log (`RealFFB_log.txt`) and the FS25 `log.txt`
show. Look for the lines with `[RealFFB] router:`.

1. Start the app, then FS25, and load a savegame.
   - The app log should say "Input router: N wheel bindings go through FS25's own controls".
   - The FS25 log should show `inspect:` lines listing the wheel's bindings.
   - If the status is 0 or -3, stop and send both logs. The keyboard path keeps working meanwhile.
2. In a vehicle, press lights, beacon and the horn (hold it). Each should act once; the horn should sound while held.
3. Exit the vehicle with the wheel button and keep it held. There should be no jump.
   - Release it and press again: now it jumps (if that button jumps on foot).
4. Switch vehicles with the buttons bound to SWITCH_VEHICLE and SWITCH_VEHICLE_BACK.
5. Select and lower or raise an implement, holding the button for hydraulic actions.
6. Use the gear paddles, combinations (two buttons) and the D-pad, including a diagonal.
7. Open the menu with the wheel button. It must not also toggle a debug overlay. Then try navigation in the menu,
   which is not expected to work yet; just note what happens.
8. Unplug the wheel's USB cable for 2 s while holding a button. The action must stop; nothing should repeat when it
   comes back.
9. Untick the option. The keyboard path must work exactly as before.

## Going back

- Untick the option: everything returns to the keyboard path, and no binding or setting is lost.
- Or install the last release over the experimental build. The router file in the mod is unused when the option is
  off.

## Known limits (first phase)

- Menus, the shop, the map and dialogs are not validated. The main menu before a game is loaded always uses the
  keyboard path, because the mod is not running there.
- Analog actions bound to pedals are routed as on/off. Full axes are never routed.
- Wheel inputs with no FS25 name do nothing while the router is on: a D-pad without a device file or a learned pair,
  for example. Use setup mode once and press them in the controls menu so they are learned.
- No per-action fallback to keys. There is never both a key and a router call for the same press.
