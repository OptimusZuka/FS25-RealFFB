# Compatibility

| Wheel | Router result | Notes |
|---|---|---|
| Fanatec CSL DD 0EB7:0020 | all bound buttons work (button 26 after learning) | two HID collections, phantom BUTTON_121, wrong file entry for B26 |
| Logitech G920 046D:C262 | all buttons + clutch-as-button (ByFe) | brake fix waiting for confirmation |
| Thrustmaster T248 044F:B696 | not tested | owner also has 2 SimTask FarmSticks (same VID) |
| Moza R5 / R3, T300, G29 | not tested | |

| Edition | Recognised as the game (keys path) | Evidence |
|---|---|---|
| Steam / GIANTS / Epic | `FarmingSimulator2025Game.exe` / `FarmingSimulator2025.exe` by image file name, or any exe in the installed game folder | Steam [FS25-test]; others [hyp] |
| Microsoft Store | same names expected under WindowsApps | [hyp], not verified (package family name not used) |

The router itself does not depend on the edition.
