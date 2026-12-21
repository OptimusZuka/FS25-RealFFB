> **Historical:** this guide was written for the November 2026 test builds. In v0.18.0 the native input is on by default; see [BUTTONS.md](BUTTONS.md).

# Test build: wheel buttons through FS25's own controls

This is a **test build**, not a release. The new option is **off by default**: until you tick it, everything works
exactly as in 0.17. The new option does not change your FS25 controls (`inputBinding.xml`), and you don't have to set up anything
again. (The old keyboard fallback could still add keys to it until 0.19.2, where that became opt-in.)

## Why some buttons didn't work (up to 0.17)

FS25 RealFFB hides your wheel from the game with HidHide. It has to: otherwise FS25 takes over the wheel and its
force feedback fights the app's. But a hidden wheel also means **FS25 can't see its buttons**.

So up to 0.17 the app did this: it read your FS25 bindings, looked up the **keyboard key** of each action, and pressed
that key when you pressed the wheel button. That breaks in three ways:

1. **One button doing two things.** In FS25 the same button can mean different things in different situations: in
   the cab it exits the vehicle, on foot it jumps. The game picks the right one. The app couldn't, so it pressed both
   keys. You exited the vehicle and then jumped, or opened the menu and a debug overlay at the same time.
2. **Actions with no keyboard key** couldn't work at all.
3. **Wrong button numbers.** FS25 numbers the buttons of many wheels differently from Windows. On the G920, X is
   button 3 in Windows but BUTTON_1 in FS25. Some buttons triggered the wrong action or nothing.

**Why this took so long to spot:** on my own setup I don't use the wheel's buttons in the game at all, I use a button
box that FS25 reads directly. So I never ran into these problems myself, and only saw them through your reports.
Thanks for reporting them.

## How it works now (with the option ticked)

The app no longer turns buttons into keys. It tells the mod which wheel buttons are pressed, and the mod hands them
to **FS25's own controls**: the same bindings you set up in the game, with the game's own rules.

- **The game decides what a button does in each situation.** Exiting the vehicle no longer makes you jump: a button
  pressed in one situation does nothing in the next one until you release it.
- **No keyboard keys are involved**, so actions without a key work too.
- **Hold, release and combinations** work the way the game handles them, for example holding the horn.
- **Steering, throttle, brake and clutch** are not affected. They work exactly as before.
- If the mod doesn't answer (main menu, or an older mod), the app switches back to the keyboard keys by itself.

Tested by the author on a Fanatec CSL DD. All of these worked through the game, with no keys:

- enter and exit the vehicle (no jump);
- switch implement;
- raise or lower the implement;
- switch vehicle;
- look around with the D-pad;
- horn.

**Not tested yet:** other wheels (that's what this test is for), and menu navigation with the wheel.

## How to test

1. Download the test build. The link is in the GitHub post, under **Artifacts**; you need to be logged in to GitHub
   on a PC browser. Install it over your current version. Your settings and bindings are kept.
2. Open the app, go to the **Buttons** page and tick
   **"Experimental: wheel buttons through FS25's own controls (no keyboard keys)"**.
3. Start FS25 and play with your **current** bindings. Don't set anything up again.
4. Try the buttons you use: lights, horn, implements, enter and exit, the D-pad, the gear paddles.

## If a button doesn't work

The usual reason is that FS25 gives that button a different number from the one the app expects. This happened
with button 26 on the author's wheel. The app can **learn** the right number from the game:

1. In the app, click **"Set up the wheel buttons in FS25"**. FS25 can now see the wheel.
2. Start FS25, load your game, and press the button that doesn't work **3 or 4 times, on its own**. You don't need to
   change any binding. Just press it.
3. Close FS25 and click **"Done: hide the wheel again"** in the app.
4. Start FS25 normally. The button should work now.

It also learns by itself whenever you assign buttons in FS25 with the app open in that setup mode.

**Still not working?** Create a diagnostic report in the app and attach it to the GitHub post. It now shows, side by
side, what the game sees and what the app sees, so the cause is visible straight away. If the button works on your
model after learning, say so too: the pair goes into the app, and other owners of the same wheel won't need to learn
it.

## Going back

Untick the option. Everything goes back to the keyboard keys exactly as before, and nothing is lost.
