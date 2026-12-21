# Wheel buttons & pedals

<p align="center"><img src="assets/input-old-vs-new.svg" alt="Old keyboard path vs native game input: wheel, RealFFB app, RealFFB mod, FS25 action system" width="900"></p>

## How it works (0.18)

HidHide hides the wheel from FS25, so that only RealFFB drives its force feedback. That also hides the wheel's buttons from the game. RealFFB reads them and the **RealFFB mod hands them to FS25's own controls**, with the bindings you already have:

- **Nothing to set up.** Bind your buttons in FS25 as usual (Settings → Controls); they keep working with the wheel hidden.
- **No remapping, no extra drivers.** `inputBinding.xml` is only read. Up to 0.19.1 the keyboard fallback could add a free key (numpad, F5-F12...) to wheel actions that had none, with FS25 closed; from 0.19.2 that only happens if you tick **Buttons → Old keyboard mode** (a backup `inputBinding.xml.realffb-backup` is kept).
- **Contexts are respected.** Only the actions of the current situation run (driving, on foot, menus).
- **Buttons, D-pad, combinations, and pedals bound as commands** all work.
- **Fallback:** if the mod does not answer (main menu, an older mod), the app presses keyboard keys instead, only while FS25 is in front. Never both at once.

The option is **Buttons → Use FS25's own controls (recommended)**, on by default.

<p align="center"><img src="assets/input-contexts.svg" alt="One button bound to Exit vehicle and Jump: only the action of the current context runs" width="900"></p>

## When a button or pedal does not work: Learn Buttons & Pedals

<p align="center"><img src="assets/learn-steps.svg" alt="Five steps: a button does nothing, open the assistant, press it twice, the app learns it, it works" width="900"></p>

**Optional.** If everything works, skip this. Some wheels number an input differently in Windows and in FS25, for example button 26 on a Fanatec CSL DD, or a pedal bound as a command. The assistant learns that one difference:

1. Open the app → **Buttons → Learn Buttons & Pedals**. Force feedback turns off and the wheel becomes visible to FS25.
2. If FS25 was open, **close it and start it again**: FS25 only detects wheels when it starts. Load your savegame and get into a vehicle.
3. Press and release the input that does not work, **twice**. The window shows:
   - *Waiting for input*
   - *Input detected*
   - *Press again to confirm*
   - *Mapping successfully learned*
4. Repeat for any other input, then click **Finish**. The wheel is hidden again and force feedback comes back. If FS25 is still open, close and restart it once: force feedback comes back by itself when it closes.

Other messages:
- **Input conflict detected:** more than one input was pressed at once, or a pedal was paired with a button. Press one input at a time.
- **No matching game input found:** the app reads the input, but FS25 reports nothing. FS25 was probably opened before the window; restart it.
- **Restart FS25:** the game cannot see the wheel yet.

**Cancel** closes the window without keeping anything new. Earlier pairs are never deleted by a new session. The list shows every learned pair; **Remove selected** deletes a wrong one. Pairs marked *built-in* were confirmed on real hardware and ship with the app:

| Wheel | Physical | FS25 | Confirmed by |
|---|---|---|---|
| Fanatec CSL DD (0EB7:0020) | button 26 | BUTTON_31 | OptimusZuka, 30 Nov 2026 |
| Logitech G920 (046D:C262) | axis 6 (clutch) | HALF_AXIS_3 | ByFe, 1 Dec 2026 |

**Export report** saves a small text file on your desktop (wheel model and learned pairs, nothing else). Attach it to an [issue](https://github.com/OptimusZuka/FS25-RealFFB/issues) to have your pairs built into the next version. Nothing is sent automatically.

Learned pairs are stored in `%APPDATA%\FS25 RealFFB\RealFFB_buttonmap_VVVV_PPPP.txt` and survive updates.

## Other options on the Buttons page

- **Set up the wheel buttons in FS25:** shows the wheel to FS25 so you can bind actions in the game's Controls menu (for a wheel that was never bound). Not needed to fix numbering; use the assistant for that.
- **Buttons → keys:** the older keyboard path, for extra keys you set up by hand and for other controllers.

Technical details: [INPUT-ROUTER.md](INPUT-ROUTER.md). Tester guide: [TESTING-BUTTONS.md](TESTING-BUTTONS.md).
