# Per-frame processing

**FS22 order [FS22-src]:**

1. `InputBinding:update`
2. `updateInput`: for each binding, read the engine value → `binding:updateInput`
3. for each event in `eventOrder` (current context, by orderValue): strongest binding → `notifyInput`; stop if
   `needUpdateAbort`
4. `frameReset` on all events

Whether FS25 keeps this order is **[unknown]**.

**Router order** (in the mod's update, called by the mission's update):

1. read the app's file;
2. watchdog;
3. rebuild the copies every 2 s if the bindings changed;
4. state of all copies (in every context);
5. combination shadowing;
6. resolve candidate events of the current context (active, target not deleted);
7. run them in orderValue order, stopping if the context changes.

Whether the mod's update runs before or after `InputBinding:update` in the same frame is **[unknown]**. Both orders
are safe for `hasFrameTriggered`: the router never repeats an event the game already triggered this frame. Whether the
order matters for FS25's per-context guard is the main open question for plan B.
