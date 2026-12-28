# FAQ

**Do I need to remap my buttons after updating to 0.18?**
No. The native game input uses the bindings you already have in FS25. Your settings, profiles, calibrations and learned pairs are kept.

**When do I need "Learn Buttons & Pedals"?**
Only if a button or pedal does not do what you bound it to in FS25. If everything works, never. See [BUTTONS.md](BUTTONS.md).

**Does RealFFB change my FS25 controls file?**
The native input never changes `inputBinding.xml`. Only the older keyboard path could add a free key to an action that had none, after a backup.

**Why must the wheel be hidden (HidHide)?**
If FS25 can see the wheel, the game and RealFFB fight over its motor and force feedback stops working. HidHide hides it only while the app is open.

**The wheel turns too hard when the GPS switches on.**
Lower *Follow strength* on the Steering and pedals page (from 0.19.2), and check that *Wheel torque (peak)* is the real value of your base. You can also untick *Wheel follows GPS steering*.

**How do I know there is a new version?**
From 0.19.2 a yellow bar appears across the top of the window. Older versions only show a button above the settings and a line in the log.

**The wheel returns slowly to the centre.**
Check your base's own damping (Fanatec: NDP/NFR, see [FANATEC.md](FANATEC.md)), and the *Center* slider. The new self-centering is a beta you can try (Force feedback page). Self-centering is still being improved, see [KNOWN-ISSUES.md](KNOWN-ISSUES.md).

**Is the new self-centering on by default?**
No. It is a beta option. The default is the 0.17.1 centering.

**Does it work with the GIANTS, Epic or Microsoft Store version?**
Yes, the installer asks for your edition and lets you choose the game and mods folders.

**Which wheels are supported?**
See [COMPATIBILITY.md](COMPATIBILITY.md). It separates wheels that were really tested from wheels that only have a profile.

**Does the app send data anywhere?**
No. Its only internet request is the update check on GitHub. Reports are files you choose to share.

**How do I go back to the previous version?**
Download the previous installer from the [releases page](https://github.com/OptimusZuka/FS25-RealFFB/releases) and run it over the current one. Your settings stay.
