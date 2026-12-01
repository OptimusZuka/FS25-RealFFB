# Contexts

- Seen in FS25: VEHICLE, PLAYER, MENU, MENU_MAP_OVERVIEW, DIALOG_MessageDialog. The mod's update keeps running in
  menus. **[FS25-test]**
- Events exist per context. The same button is often bound to different actions that only exist in one context: in
  the cab ENTER exits, on foot JUMP; the D-pad left was look + pick colour + switch vehicle. **[FS25-test]**
- **The router's capture rule:**
  - a press that started in one context fires nothing in another one until it is released;
  - the eligible events are resolved before any callback runs;
  - if a callback changes the context, the rest of that frame is dropped.

  FS25 itself has a similar guard (`recievedDownFlankInCurrentContext`, `enteredNewContextThisFrame`). **[FS25-test]**
  for the fields, **[hyp]** for their exact rule.
- **Tab case:** in one session SWITCH_VEHICLE had 1 active event in PLAYER and 0 in VEHICLE. That explains why Tab
  did nothing in the cab, but not why. See known-issues.md.
