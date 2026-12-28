<p align="center">
  <img src="docs/banner.png" alt="ZukaForce presents FS25 RealFFB - real force feedback for Farming Simulator 25, created by OptimusZuka">
</p>

<p align="center">
  <a href="../../releases"><img src="docs/badges/version.svg" alt="version"></a>
  <a href="../../releases"><img src="docs/badges/downloads.svg" alt="downloads"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-FFCC00?labelColor=111111" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/languages-EN%20%7C%20PT%20%7C%20ES%20%7C%20FR-FFCC00?labelColor=111111" alt="languages">
  <img src="https://img.shields.io/badge/price-free%20to%20download-FFCC00?labelColor=111111" alt="free to download">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-all%20rights%20reserved-FFCC00?labelColor=111111" alt="all rights reserved"></a>
  <a href="https://ko-fi.com/optimuszuka"><img src="docs/badges/kofi.svg" alt="support on Ko-fi"></a>
</p>

<p align="center">
  <a href="../../releases/tag/v0.19.2"><b>⬇ Download v0.19.2 (beta)</b></a> ·
  <a href="https://optimuszuka.itch.io/fs25-realffb">🎮 Also on itch.io</a> ·
  <a href="docs/INSTALL.md">Installation guide</a> ·
  <a href="docs/COMPATIBILITY.md">Supported wheels</a> ·
  <a href="docs/BUTTONS.md">Wheel buttons</a> ·
  <a href="docs/FAQ.md">FAQ</a> ·
  <a href="docs/TROUBLESHOOTING.md">Troubleshooting</a> ·
  <a href="https://ko-fi.com/optimuszuka"><b>☕ Support on Ko-fi</b></a>
</p>

<p align="center">
  <a href="https://ko-fi.com/optimuszuka"><img src="assets/kofi-coffee.png" alt="OptimusZuka with a coffee: support on Ko-fi" width="120"></a>
</p>

<p align="center">
  FS25 RealFFB is <b>free</b> and stays free. If it made the game better for you, <a href="https://ko-fi.com/optimuszuka"><b>buy the author a coffee on Ko-fi</b></a> and support its development (and the OptimusZuka videos).
</p>

<p align="center">PayPal or card · no account needed</p>

> 🙏 **Special thanks to TheNobunaga**, who tirelessly tested the mod build after build and kept sending honest, detailed feedback. Thanks to him, the force feedback is finely tuned and the Logitech **G29**, the wheel most of the community drives with, is confirmed compatible. Thanks also to **barbudo_nippon** <a href="https://twitch.tv/barbudo_nippon" title="barbudo_nippon on Twitch"><img src="https://cdn.simpleicons.org/twitch/9146FF" alt="Twitch" width="16" height="16"></a>, who tested the Logitech **G27**, and to **ByFe**, who tested the Logitech **G920** build after build and helped track down the wheel button, pedal and vehicle-switching bugs behind the new native game input in 0.18.

---

## The problem

Farming Simulator 25 supports steering wheels, but its force feedback is almost non-existent. On a direct drive base like the Fanatec CSL DD the wheel feels loose: no weight, no return to centre, no feel of the ground. Changing the game settings does not help, because the game does not generate those forces.

## The solution

**FS25 RealFFB** creates the force feedback outside the game. A small mod reads what your vehicle is doing every frame, and a Windows app turns that into real forces at your wheel, the way racing sims and truck simulators do it.

<p align="center">
  <img src="docs/images/screenshot-main-0.19.1.png" alt="FS25 RealFFB 0.19.1: settings, live commands and forces" width="900">
  <br><sub>The interface: settings on the left, live commands and forces on the right.</sub>
</p>

## New in 0.19.2

Fixes and safety, from your reports after 0.19.1.

- **GPS and AI workers take the wheel gently** on direct drive bases: it starts slowly, and a new **Follow strength** slider sets how strong it is. Asked for by **DerTaps** (Simucube 2 Pro). Tested in simulation only: start low and keep your hands clear the first time.
- **Safer calibration:** the test pulse starts very light and stops as soon as the wheel moves.
- **You see when there is a new version:** a yellow bar across the top of the window.
- **MOZA:** the R5 Pro gets its 6 Nm, and the arrows on the rims should now work (to be confirmed by owners).
- **Thrustmaster T598:** the wheel measurement works, and the wheel moves much less while it follows the GPS. Confirmed by **martintrucker67**.
- **Installer:** no longer hangs on PCs whose Windows account is called "User", and it can find the wheel when HidHide's own list is empty.

Everything else is in the [changelog](CHANGELOG.md).

## New in 0.19.1

**A new live vehicle view, in the colours of the vehicle you drive**, and fixes for the problems you reported after 0.19.0.

<p align="center">
  <img src="docs/images/vehicle-views.png" alt="New live vehicle view in 0.19.1: tractors, a combine, a truck and a pickup in the colours of the vehicle, with the force colours on the wheels" width="900">
</p>

- **Redrawn vehicles:** shaped hood and cab, roof, mirrors, work lights and beacon, lugged tyres that roll with the vehicle, a header with its reel, a grain tank, a trailer, light and a soft shadow.
- **The colours of your vehicle:** the base colour you chose in the game's shop; if the vehicle has none, the brand's usual colours (John Deere, Case IH, Fendt, Claas, New Holland, Massey Ferguson, Kubota and more); otherwise a colour per vehicle type. Only colours: no logos.
- **MOZA bases** (R5, R5 Pro, R9 and the others): force feedback no longer disappears after a calibration, a wheel measurement or a safety stop. Found by **bricke1994** on an R9.
- **Lighter mod in game:** the mod no longer reads its files from disk on every frame, and its diagnostic logging is off by default. Reported with measurements by **andersfriedrich73-oss**.
- **Thrustmaster T598:** in Advanced Mode it reports the same USB ID as the T248, so the app cannot tell them apart. Choose it in **Hardware → Calibrate force** to get the direct drive profile and 5 Nm.
- **AI workers and GPS** are now two separate "wheel follows" options (requested by **Muecke74**).

> The MOZA, T598 and vehicle colour changes are built and tested on simulated data. If something behaves differently on your setup, please [open an issue](../../issues) with the app log: the line **"Vehicle look"** says where the colour of your vehicle came from.

## New in 0.19

- **Every pedal axis is read:** pedals the app could not see now work (confirmed on a Logitech MOMO Racing). New per-pedal **Invert** and **Brake response**.
- **Unknown wheel torque:** the app asks once and offers to calibrate, instead of assuming 20 Nm.
- **The GPS keeps driving** when you touch the wheel; taking over with the wheel is an advanced option.
- **Safety:** pedals are released at once if the wheel stops answering.
- **Changing button bindings** is now at the top of the Buttons page, with an explanation.

<p align="center">
  <img src="docs/assets/pedals-0.19.svg" alt="How 0.19 reads your pedals: standard axes as before, plus every axis Windows reports; Detect prefers the standard axes; a missing axis gives 0 percent; pedals drop to 0 if the wheel stops answering" width="900">
</p>

<table>
  <tr>
    <td width="50%"><img src="docs/images/screenshot-pedals.png" alt="Steering and pedals page: Detect, Invert per pedal and Brake response"><br><sub><b>Steering and pedals:</b> Detect each pedal, Invert, Brake response, and (0.19.1) separate "follows AI workers" and "follows GPS steering".</sub></td>
    <td width="50%"><img src="docs/images/screenshot-buttons.png" alt="Buttons page: how to change a binding, and Set up the wheel buttons in FS25 at the top"><br><sub><b>Buttons:</b> changing a binding is now the first thing on the page.</sub></td>
  </tr>
</table>

Full notes: [CHANGELOG](CHANGELOG.md) · Known issues: [KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md) · Wheels tested: [COMPATIBILITY.md](docs/COMPATIBILITY.md)

## New in 0.18

**Your wheel's buttons now go straight into Farming Simulator's own controls.** The bindings you already have keep working, the game decides what each button does in each situation, and nothing is faked through the keyboard anymore. No remapping, no extra drivers.

<p align="center">
  <img src="docs/assets/input-old-vs-new.svg" alt="Old keyboard path vs native game input: wheel, RealFFB app, RealFFB mod, FS25 action system" width="900">
</p>

- **A button that does not work?** Open **Buttons → Learn Buttons & Pedals**, press it twice, done. Only needed when something does not work. [How it works](docs/BUTTONS.md)
- **New self-centering (beta):** lighter and more progressive near the centre. Optional; still being refined. [Details](docs/CENTERING-0.18.md)
- **Road bumps no longer fight the centering**, the clutch pedal reaches the game, and the installer supports Steam, GIANTS, Epic and Microsoft Store.

Full notes: [CHANGELOG](CHANGELOG.md) · Known issues: [KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md)

## Live vehicle view

The app draws the vehicle you are driving, seen from above, with each wheel in the position the game reports and the front wheels turning with the steering. Every part lights up where the force at your wheel comes from:

| Colour | Force | Where you see it |
|---|---|---|
| 🔵 **Blue** | steering and centering | outline of the wheels that steer |
| 🟠 **Orange** | suspension bumps | the bar next to that exact wheel, and a halo under it |
| 🟢 **Green** | ground surface | a glow under the tyres touching the ground |
| 🔴 **Red** | engine | a glow under the hood (or the engine of the combine) |

A collision flashes at the point of impact, and the bars at the bottom show how strong each force is right now. The **Pin vehicle** button opens a small window with the same drawing that you can keep over the game.

**Where the colours come from (0.19.1).** When you get into a vehicle, the mod reads its brand, the base colour chosen in the shop and its size, and the app paints the drawing in that order of preference: **shop colour → brand colours → vehicle type colour**. A vehicle from a mod with an unknown brand and no colour option gets the colour of its type. The app log has one line per vehicle, for example `Vehicle look: JOHNDEERE - colour #307D12 from the shop colour`.

## What you feel

| | |
|---|---|
| 🛞 **Realistic centering** | Optional. Cars and trucks return the wheel to centre; tractors with hydrostatic steering, articulated loaders, tracked machines and lever-steered machines do not, like the real ones. Override any vehicle with Auto · On · Off. |
| 🔑 **Engine start** | The wheel reacts the moment you turn the key: starter-motor pulses, a short rock when the engine catches, then idle vibration that follows RPM and load. Strong in tractors, light in trucks and pickups, with its own slider. |
| 🌾 **Terrain** | Tarmac, dirt, grass and fields each feel different. On the road you feel the hum of the agricultural tyres. |
| 🕳️ **Bumps and impacts** | Suspension bumps, potholes and collisions reach the wheel with the right strength. |
| 🤖 **AI and GPS steering** | The wheel can turn by itself while an AI worker or the GPS steers (two separate options, with a *Follow strength* slider from 0.19.2). The game keeps the steering until you switch the GPS or the worker off with the game's own key; taking over by turning the wheel is an advanced option, off by default. |
| 🚜 **Live vehicle view** | A top-down drawing of your vehicle, in its own colours, lights up where each force comes from, with a compact "Pin vehicle" window to keep over the game. |
| 🎚️ **Per-vehicle profiles** | Every tractor or machine keeps its own tuning, switched automatically when you change vehicle. |
| 🎮 **Other controllers untouched** | Button boxes, throttle quadrants and shifters keep working directly in the game. |
| 🌍 **4 languages** | English, Portuguese (Brazil), Spanish and French, in the app and in the installer. |
| 🔄 **Updates** | The app tells you when a new version is out and installs it only with your permission, after checking the file. |

<p align="center">
  <img src="docs/images/realistic-centering.png" alt="Realistic centering: which steering types return to centre in real life" width="900">
  <br><sub>The realistic centering rules.</sub>
</p>

## Safety first

- **STOP / Esc** cuts every force instantly.
- A **watchdog** stops all forces if the app freezes for more than 150 ms, also during the wheel measurement, the guided test and the calibration (from 0.19.2).
- An **oscillation guard** calms the wheel if it starts shaking around the centre.
- The sum of all forces never goes above the **Maximum force** you set, and unknown wheels start with low forces.
- For an identified wheel base the **peak torque can never be set above the manufacturer's value** (MOZA R5: 5.5 Nm).

**Privacy:** the app sends no telemetry and collects no data. Its only internet request is the check for a new version on GitHub. The **Support FS25 RealFFB** button only opens the Ko-fi page (`https://ko-fi.com/optimuszuka`, fixed in the code) in your web browser; nothing is sent by the app.

## Supported wheels

FS25 RealFFB talks to the wheel through standard **DirectInput** force feedback, so it is built to work with most PC wheels. It only calls a wheel *confirmed* after a real test.

| Status | Wheels |
|---|---|
| ✅ **Confirmed working** | Fanatec **CSL DD 8 Nm** · Logitech **G920** (incl. native button input) · Logitech **G29** · Logitech **MOMO Racing** · MOZA **R5** · MOZA **R5 Pro** · **Simucube 2 Pro** · Thrustmaster **T128** |
| 🔵 **Force feedback reported working** | Logitech **G27** · MOZA **R9** (with the 0.19.1 fix) · Thrustmaster **T300 RS GT** (button bindings still wrong with other devices) |
| 🟠 **Known issues** (reports open) | Thrustmaster **T248** (buttons), **T598** (choose the model in Calibrate force; hiding the wheel to be confirmed) · MOZA **R12** (no details yet) · CAMMUS **C5** (no force feedback yet) |
| 📄 **Profile only, not tested yet** | Fanatec GT DD Pro, Podium, ClubSport, CSL Elite · Logitech G923, G PRO, G25, Driving Force GT · Thrustmaster T150, TX, T500 RS, T-GT, TS-XW, TS-PC, T818 · MOZA R3, R16, R21 · Simucube 2 Sport / Ultimate, Simucube 3 · Simagic · Asetek, VRS |
| ❌ **Not supported** | Logitech TRUEFORCE (proprietary SDK; normal force feedback still works) |

Per wheel and per feature (force feedback, pedals, clutch, buttons, D-pad, native input), with testers: **[Compatibility](docs/COMPATIBILITY.md)**.

> **Installer:** HidHide is set up automatically for any wheel that Windows reports with force feedback, of any brand. See [how the wheel is set up](docs/INSTALL.md#how-the-wheel-is-set-up-in-hidhide).

Own a wheel that is not confirmed yet? Open the app → **Hardware** → **Measure my wheel** (25 s, hands off: the app measures how your base returns the wheel) and **Test my wheel**, drive a few minutes, then **Export compatibility report** and attach it to an [issue](../../issues). That is how a wheel becomes confirmed.

## Install

1. Open the **[latest release (v0.19.2)](../../releases/tag/v0.19.2)** and download `FS25_RealFFB_Setup_0.19.2.exe`.
   You can also download the same installer from [itch.io](https://optimuszuka.itch.io/fs25-realffb).
2. Run it and follow the steps. The installer finds the game, installs HidHide and sets up your wheel by itself. Then unplug and replug the wheel's USB cable once.
3. Open the **FS25 RealFFB** shortcut. It starts the app and the game.
4. In the game, enable the **Real FFB Telemetry** mod in your savegame.

> **Official downloads** are only on [GitHub](../../releases), [itch.io](https://optimuszuka.itch.io/fs25-realffb) and [KingMods](https://www.kingmods.net/en/fs25/mods/85080/realffb-real-force-feedback). Other mod sites re-upload the files without checking them: compare the SHA-256 with the release if you got it elsewhere.

### Your first drive

1. **Open the app first, then the game** (the shortcut does both). The app shows **NOT OPEN** until it has the wheel, and **FS25 connected** once the mod talks to it.
2. **Torque of your wheel:** if the app does not know your base, it asks once. Choose your model in **Hardware → Calibrate force** (or type its peak torque). A wrong, too high value makes every force weaker.
3. **Get into a vehicle.** The forces start when you drive; on foot or in the menus the wheel is quiet.
4. **Tune to taste** on the main page: *Force multiplier* for overall strength, *Maximum force* as the safety ceiling, and the sliders **Centering**, **Surface**, **Bumps** and **Engine**. Every vehicle keeps its own settings.
5. **Buttons:** the bindings you already have in FS25 keep working. A button that does nothing? **Buttons → Learn Buttons & Pedals**.
6. **Something wrong?** Press **STOP** or **Esc** to cut every force, then **Create diagnostic report** and attach it to an [issue](../../issues).

Nothing to compile, no Python, no Visual Studio. The installer:
- needs administrator rights only for HidHide, which is a driver;
- backs up everything it changes;
- leaves your PC as it was when you uninstall, and asks whether to remove HidHide too.

> **About the Windows warning:** the installer is **not digitally signed yet**.
> - **SmartScreen** may show "Windows protected your PC". Click "More info" → "Run anyway".
> - With **Smart App Control** on, Windows blocks the installer. Download `FS25_RealFFB_BuildOnPC_x.y.z.zip` from the same release instead, extract it and double-click `install.bat`: it builds the app on your PC with the compiler included in Windows.
>
> Every release lists SHA-256 checksums so you can check the file is the original. See [INSTALL.md](docs/INSTALL.md) and [SIGNING.md](docs/SIGNING.md).

**Fanatec users:** see [docs/FANATEC.md](docs/FANATEC.md) for the recommended base settings. **Logitech users:** turn off the centering spring in Logitech G HUB.

## How it works

<p align="center">
  <img src="docs/architecture.svg" alt="Architecture: mod in FS25, RealFFB.exe and the wheel" width="900">
</p>

1. **The mod** (`FS25_RealFFBTelemetry`) runs inside FS25 and reads the vehicle you drive: speed, mass, surface, suspension, engine, steering type and angle, and (0.19.1) its brand, colour and size. It sends them to the app through a local Windows pipe, up to ~120 times per second while you drive and only a sign of life when you are on foot or in a menu.
2. **RealFFB.exe** computes the forces in newton-metres and sends them to the wheel through DirectInput in exclusive mode: speed-dependent centering, damping and friction, bumps, surface texture and engine vibration. The sum never goes above your *Maximum force*.

<p align="center">
  <img src="docs/assets/ffb-sources.svg" alt="Where the forces come from: FS25 telemetry, the app's force sources, and the DirectInput effects sent to the wheel" width="900">
</p>

3. **HidHide** ([Nefarius](https://github.com/nefarius/HidHide)) hides the wheel from the game, so only RealFFB.exe controls its force feedback and the game cannot override it. When the app closes, the wheel works normally in other games again.
4. **The command bridge** passes your steering and pedals back to the game through a small local file that the mod reads (about 60 times per second while you drive with it, far less otherwise).
5. **Wheel buttons** go the same way: the app reads them and the mod hands them to FS25's own controls, so the game decides what each button does in each situation.

## FAQ

**Is it free?** Yes, FS25 RealFFB is free to download and use for personal, non-commercial use.

**Does it work with the GIANTS eShop (or Epic) version, not Steam?** Yes. From 0.18.0 the installer asks which version you play (Steam, GIANTS eShop, Epic Games or Microsoft Store) and shows the game folder and the mods folder it found, so you can confirm them or pick others (handy if your game or your mods are on another drive). The app then opens that version of the game directly instead of going through Steam.

**Does it work with the Microsoft Store / Xbox app / Game Pass edition?** From 0.15.2 the installer and the app find that edition too (its profile and mods are in a different folder from Steam's). Open FS25 once before installing. Reported working by a player on that edition.

**Does it change the game files or my savegames?** No. It is a normal FS25 mod plus a separate app. The installer adjusts the joystick, vibration and force feedback options in `game.xml`, keeps a backup and restores it when you uninstall.

**Do I need to remap my wheel buttons for 0.18?** No. The bindings you already have in FS25 are used as they are. Only if a button or pedal does not work, use **Buttons → Learn Buttons & Pedals** ([guide](docs/BUTTONS.md)).

**Does it work in multiplayer?** The mod reads only the vehicle you are driving on your own PC.

**My wheel is not listed as confirmed. Will it work?** If it supports DirectInput force feedback it very likely will. The app reads what the wheel can do and starts with low forces. Please send a compatibility report.

**Does it work on a dedicated server?** Yes. The game does not send wheel ground contact to multiplayer clients, so there the app keeps the centering but has no terrain texture or impact detection.

**The forces feel weak.** Check *Wheel torque (peak)*: it must be your base's real value (G27 2.5 Nm, MOZA R5 5.5 Nm). A number above the real one makes the forces weaker; a number below it makes them much stronger than shown, which is not safe on a strong base. Leave it at the real value and use the *Force multiplier* to make everything stronger or lighter.

**The steering of my tractor feels a little heavy and does not return to centre.** With realistic centering on, that is intended: hydrostatic steering has some viscous weight and does not self-centre. You can switch it per vehicle.

More answers: [docs/FAQ.md](docs/FAQ.md).

## Help and feedback

- **Something not working?** In the app, click **"Create diagnostic report"** and attach the file to an [issue](../../issues). The report does not include your user name or PC name.
- **Tested a wheel?** Send the compatibility report from the Hardware page.
- How to report, and what to attach: [REPORTING-BUGS.md](docs/REPORTING-BUGS.md) · Known issues: [KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md)

## Project layout

```
src/RealFFB/         app: physics, mixer, safety, device adapters, UI, profiles, updates
src/RealFFB.Setup/   installer helper: detection, HidHide, game.xml, diagnostics
mod/                 FS25 Lua mod
installer/           Inno Setup script
tests/               automated tests with simulated wheels (no hardware needed)
docs/                guides, images and developer notes (charts in docs/assets, made by tools/charts/make_visuals.py)
```

`build.bat` builds everything into `dist\` and runs the tests.

## Creator

<table>
  <tr>
    <td width="170"><img src="docs/images/optimuszuka.png" alt="OptimusZuka" width="150"></td>
    <td>
      <b>FS25 RealFFB</b> is created, designed and tested by <b>OptimusZuka</b> (ZukaForce) 🇧🇷, a sim driver who wanted his Fanatec CSL DD to feel like a real tractor in Farming Simulator 25.<br><br>
      Development was assisted by an AI tool (Claude, by Anthropic). Every design decision, test and tuning choice is the author's. See <a href="NOTICE.md">NOTICE.md</a>.
    </td>
  </tr>
</table>

## License

**Copyright © 2026 OptimusZuka. All rights reserved.** Free to download and use for personal, non-commercial use; see [LICENSE](LICENSE) for what is and is not allowed. Versions up to v0.6.0 were published under the MIT License and those copies keep it.

HidHide is a separate project by Nefarius Software Solutions with its own license. It is downloaded from its official repository and not redistributed here.

Farming Simulator is a trademark of GIANTS Software, Fanatec of Endor AG, Logitech of Logitech International, and other wheel brands of their respective owners. This project is not affiliated with any of them.
