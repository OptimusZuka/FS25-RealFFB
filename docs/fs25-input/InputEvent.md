# InputEvent

Fields seen on FS25 events **[FS25-test]** (inspect dump): `actionName, targetObject, callback, triggerUp, triggerDown,
triggerAlways, callbackState, orderValue, isActive, hasFrameTriggered, id` and more. Run the Input Inspector for the
full list.

FS22 `notifyInput(binding)` **[FS22-src]**:

```lua
local up   = self.triggerUp and binding.isUp
local down = self.triggerDown and binding.isDown and not self.triggerAlways
local held = self.triggerDown and self.triggerAlways and binding.isPressed
local cont = not self.triggerDown and self.triggerAlways
if not self.hasFrameTriggered and (up or down or held or cont) then
  self.hasFrameTriggered = true
  binding:setFrameTriggered(not cont)
  self.callback(self.targetObject, self.actionName, binding.inputValue, self.callbackState,
                binding.isAnalog, binding.isMouse, binding.deviceCategory, binding)
end
```

FS25 differs **[FS25-test]**:

- FS25 bindings have `isDownFlank` / `isUpFlank`, `recievedDownFlankInCurrentContext` (sic) and
  `enteredNewContextThisFrame`. None of these exist in FS22.
- FS25's notifyInput therefore uses other conditions **[hyp]**: probably flanks plus a guard that a release only
  counts if the press happened in the current context.
- With these fields set by the router, most actions run natively. ENTER and SWITCH_VEHICLE did not (plan B, see
  known-issues.md).

`hasFrameTriggered` is reset by the game at the end of its frame (`frameReset`) **[FS22-src]**. Our own tests rely on
that. If the game already ran an event this frame (for example from the keyboard), the router does not run it again.
