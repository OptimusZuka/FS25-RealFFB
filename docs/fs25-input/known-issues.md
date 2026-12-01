# Known issues

## Plan B (ENTER, SWITCH_VEHICLE)

- **Symptom:** `notifyInput(copy)` returns without running the event. The router then calls the callback directly,
  once per edge, with the FS22 arguments.
- **Evidence [FS25-test]:**
  - happens only for actions that change the context (exit or enter, switch vehicle);
  - others (implements, horn, D-pad look) go natively.
- **Hypotheses [hyp]:**
  1. These events trigger on the **release** (`triggerUp`), and FS25's release guard rejects our copy. Possible
     causes: `enteredNewContextThisFrame`, a flag reset by the game on the original binding but not on our copy, or
     the order relative to `InputBinding:update`.
  2. FS25 checks a field we don't set (for example the binding's membership in the event's binding list).
  3. The game expects the binding to belong to the event's own binding set (copy identity).
- **What the Inspector logs** at d>=1 for the first 6 plan-B cases:
  - the event's flags (`up/down/always/active/order/state`);
  - every scalar field of the copied binding **before and after** notifyInput.

  One exit-vehicle press is enough to tell hypotheses 1 and 2 apart.
- **Status:** plan B stays until there is evidence that an alternative works.

## Tab not switching vehicles (1 Dec)

- **Evidence [FS25-test]:** SWITCH_VEHICLE had 1 active event in PLAYER and 0 in VEHICLE. The keyboard Tab is read by
  the game itself.
- **Checked with tests (simulated):**
  - the router never modifies the game's bindings (copies only);
  - it only sets `hasFrameTriggered` on events, which the game resets;
  - with no wheel input it touches nothing;
  - it never activates events;
  - a callback removing events is handled.
- **Not checked:** whether a plan-B callback of SWITCH_VEHICLE leaves the game in a state where it no longer
  registers SWITCH_VEHICLE in the cab.
- **Next test:** same savegame with the router OFF. The Inspector now logs, on every context change, how many
  ENTER / SWITCH_VEHICLE(_BACK) / JUMP events are registered and active.

## Other

- After setup mode, FS25 once took exclusive FFB control ("CONFLICT"); the app recovered. HidHide only blocks new
  opens. **[FS25-test]**
- Menus (shop, map navigation) are not validated.
