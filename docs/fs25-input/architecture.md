# Architecture

```
wheel (hidden by HidHide)
  --DirectInput--> app: physical keys B<n> (buttons), P0..3 (D-pad up/right/down/left), A<n> (pedals off rest)
  --ButtonNames--> FS25 names (BUTTON_n, HALF_AXIS_n)
      priority: pairs seen on the real wheel (learned or shipped) > FS25 device file (buttons/D-pad only) > defaults
  --ButtonBridge--> modSettings/FS25_RealFFB_buttons.xml
      <b q=seq e=on v=VID p=PID n="pressed names" t="last 16 transitions" d=diag i=inspect/>
  --mod (every frame, RealFFBInputRouter.update)-->
      1. copy (Binding:clone) of every game binding whose deviceId is the hidden wheel
      2. state of each copy, set by the router (press/release edges, FS25 field names)
      3. events of the CURRENT context for each copy's action, active only
      4. InputEvent:notifyInput(copy); plan B if it does not take it (see known-issues.md)
```

Rules:

- **One path at a time.** When the mod reports routed bindings (`irt>0`), the app stops turning the wheel's
  game-imported bindings into keys. Buttons the player set up by hand in the app keep their key. The switch only
  happens while nothing is held.
- **Never writes** `inputBinding.xml` or the game's own Binding objects. An inactive event is never activated.
- **Wheel visible to FS25** (setup mode): the router stays out, and the mod reports what the game sees (`wbt`) so the
  app can learn the numbering.
- **Watchdog:** 500 ms without data from the app releases everything. After a reconnect, old transitions are history
  and never replayed.
- **Driving controls** (AXIS_ACCELERATE/BRAKE/MOVE_SIDE/CLUTCH_VEHICLE) go through the existing bridge, never through
  the router and never as keys.
