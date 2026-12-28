# Known issues (v0.19.2)

## Fixed in 0.19.2, waiting for confirmation from the people who reported it
These were built and tested on simulated data only.
- **GPS / AI turning the wheel hard on strong direct drive bases** (Simucube 2 Pro, #23): softer start and *Follow strength* slider.
- **Arrows on MOZA rims** not working (#13).
- **MOZA R5 Pro** treated as 5.5 Nm instead of 6 Nm (#20).
- **Wheel never hidden because HidHide's own device list is empty** (one PC with a Thrustmaster T598, #17). The cause is not confirmed; the setup now reads the wheel's address from Windows.

## Open
- **Slight movement of the wheel while it follows the GPS** on bases with little damping (T598, #17): much smaller in 0.19.2 according to the owner, not gone.
- **Short stutters measured in game** (up to 6.5 ms, #18): the mod's file reads were reduced in 0.19.1 and one more check is spread over several frames in 0.19.2. We have not proven that the mod causes them.
- **Force-closing the app** (End task) can leave the wheel hidden from other games until RealFFB is opened and closed again.

## Vehicle switching (TAB)
**Tab works once on foot, then never inside a vehicle?** Check your bindings. If one wheel button is bound both to *Switch vehicle* and to another action that exists inside vehicles (for example *Look left/right* on the D-pad), FS25 drops *Switch vehicle* inside vehicles entirely, so even the Tab key does nothing there. On foot there is no conflict, which is why the first Tab works. Fix: remove that button from one of the two actions. Found with the 0.19 Tab diagnostics on a Fanatec CSL DD (D-pad button 20 bound to both).

A fix has been implemented for an issue where switching vehicles using the TAB key could stop working. Although the fix has been confirmed in testing, we are continuing to investigate and monitor potential occurrences across different setups.

*Background:* when a button switched vehicle, the rest of that frame's input was still processed for the old vehicle. The input router now stops the frame as soon as the controlled vehicle changes, or when the game asks to stop (`needUpdateAbort`). Confirmed on a Logitech G920 by ByFe. If TAB still fails for you, please send `RealFFB_log.txt` (see [REPORTING-BUGS.md](REPORTING-BUGS.md)).

## Self-centering: ongoing development
We are actively refining the steering self-centering behaviour to achieve a smoother, more progressive and natural driving experience.

While improvements have been made, self-centering remains an active area of development. Some wheelbases may still experience slow or uneven steering return depending on the vehicle, surface and wheel configuration.

We are continuing to investigate and improve this behaviour.

- The **new self-centering is a beta option** (Force feedback → New self-centering (beta)). The 0.17.1 centering stays the default.
- With the beta on, a released wheel can still hesitate a little ("stops, then comes back") on rough ground, and the wheel can feel heavy on some bases. Reported on a Fanatec CSL DD, 1 Dec 2026.
- Bases with strong built-in damping return slowly whatever the app requests. On a Fanatec this is NDP/NFR in the wheel's menu. A bench test on a CSL DD measured about 0.005 Nm of built-in braking per °/s.
- The curves in the docs are the force the app *requests*, not torque measured at the motor.

## Wheels with open reports
- **Thrustmaster T248 / T300 RS GT:** buttons not working or mapped wrong in 0.17.x. Not retested with the native game input yet.
- **MOZA R5:** buttons not working (0.17.x); clutch fixed in 0.18, waiting for confirmation.
- **CAMMUS C5:** no force feedback (steering works). Waiting for a log.

See [COMPATIBILITY.md](COMPATIBILITY.md) for the status of every wheel.

## General
- The wheel must be hidden by HidHide; FS25 only notices a change after it is restarted. That is why the learning assistant asks you to restart FS25.
- With the native input, the mod must be 0.18. With an older mod the app falls back to keyboard keys.
- The installer is not digitally signed yet (SmartScreen / Smart App Control): see [INSTALL.md](INSTALL.md).
