# Test evidence (real log lines)

**30 Nov 2026, CSL DD (author):**

```
router: inspect: context=VEHICLE contexts=table actionEvents=table actions=table deviceIdToInternal=table
router: inspect: Binding=table Binding.clone=function InputEvent.notifyInput=function threshold=0.1
router: 8 binding(s) of the hidden wheel 0EB7:0020 routed (copy: clone)
router: SWITCH_IMPLEMENT held across a context change: ignored until released      <- test 1: no press edge from updateInput
router: inspect: copied binding of ...: isDownFlank:boolean isUpFlank:boolean recievedDownFlankInCurrentContext:boolean enteredNewContextThisFrame:boolean ...
router: notifyInput did not take the input; calling the event callback directly    <- plan B (ENTER, SWITCH_VEHICLE)
router: BUTTON_31 -> HONK: run                                                    <- horn after learning (9x)
router: setup mode: FS25 sees BUTTON_121,BUTTON_31 pressed on the wheel           <- phantom 121
```

**1 Dec 2026:**

```
router: SWITCH_VEHICLE: 1 active event(s) in context PLAYER
router: SWITCH_VEHICLE: 0 active event(s) in context VEHICLE        <- Tab case
```

**1 Dec 2026, G920 (ByFe):**

```
Input router (setup): FS25 sees BUTTON_18, the app sees P1          <- D-pad right = BUTTON_18
Input router (setup): FS25 sees -, the app sees A6                  <- clutch on DirectInput slider
inputBinding: CLT HALF_AXIS_3, BRK HALF_AXIS_2, ACC HALF_AXIS_1; file: ACC 10, BRK 11, CLT 12 (RZ)
"the break pedal toggles the change" -> file RZ = Windows brake
```

Simulated only (tests/lua stand-ins): `notifyInput`'s trigger rules, `frameReset`, and context swaps. The replay
fixture `tests/lua/fixtures/csldd-exit-hold.rec` reproduces the shape of the exit-with-held-button sequence. It is not
a reproduction of FS25's engine.
