# Binding

- One player binding: `deviceId` ("0_VVVV-PPPP-..." for DirectInput devices, "KB_MOUSE_DEFAULT", "0_XINPUT_GAMEPAD"),
  `axisNames` (e.g. `{ "BUTTON_7", "BUTTON_1" }` for a combination), `axisComponent`, `neutralInput`, `index`.
  **[FS25-test]** **[FS22-src]**
- The hidden wheel's bindings stay in `action.bindings` with their deviceId and `isActive=false`. **[FS25-test]**
- `Binding:clone()` exists in FS25. **[FS25-test]**
- **`Binding:updateInput(value, active)` on a clone gave no press edge in FS25** (first test, 30 Nov). The router does
  not use it: it sets the state fields itself (`R.setState`): `isDown/isUp/isPressed`, `isDownFlank/isUpFlank`,
  `inputValue`, `isInputActive`, `hasFrameTriggered=false`, `recievedDownFlankInCurrentContext` (true on press, false
  once released) and `enteredNewContextThisFrame=false`. **[FS25-test]**
- The threshold `Binding.PRESSED_MAGNITUDE_THRESHOLD` is 0.1. **[FS25-test]**
- Shadowing: when a combination is active, single bindings that are its subset are shadowed (FS22 does this per
  device). The router does the same. **[FS22-src]**
- **Open question:** is the full FS25 field list complete? The Inspector prints a copied binding field by field,
  before and after notifyInput.
