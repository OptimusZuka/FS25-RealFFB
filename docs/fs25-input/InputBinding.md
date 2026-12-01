# InputBinding (`g_inputBinding`)

| Field / function | What it is | Evidence |
|---|---|---|
| `currentContextName` | name of the active context ("VEHICLE", "PLAYER", "MENU", "MENU_MAP_OVERVIEW", "DIALOG_MessageDialog"...) | [FS25-mods] [FS25-test] |
| `contexts[name].actionEvents[action]` | list of events registered for an action in that context | [FS25-mods] [FS22-src] |
| `actionEvents` | the current context's table (swapped by setContext) | [FS25-test] [FS22-src] |
| `actions` | all actions; `action.name`, `action.bindings` | [FS25-test] [FS22-src] |
| `nameActions[actionName]` | action by name | [FS25-sig] [FS25-doc] |
| `deviceIdToInternal[deviceId]` | connected devices only. A hidden wheel is absent; in setup mode it is present, and the CSL DD shows **two** entries (Col01/Col02) | [FS25-test] |
| `registerActionEvent(actionName, target, callback, triggerUp, triggerDown, triggerAlways, startActive, callbackState, disableConflictingBindings, reportAnyDeviceCollision)` | returns `success, eventId` | [FS25-sig]; examples in FS25 mods |
| `setContextEventsActive(contextName, actionName, isActive)` | sets the active state of a context's events | [FS25-doc] |
| `updateInput()` per frame: walks `eventOrder` (active events of the context, sorted by orderValue), picks the strongest binding per event, calls `event:notifyInput(binding)`, stops on `needUpdateAbort`, then `frameReset()` on every event | | [FS22-src] only |
| `resolveBindingDevices()`: a missing device's bindings can be moved to another connected device of the same name or category | | [FS22-src]; not seen in FS25 (the hidden wheels' bindings stayed with their deviceId) |
| Engine `getInputButton(id, internalDeviceId)`, `getInputAxis(id, internalDeviceId)`; `Input.buttonIdNameToId`, `Input.axisIdNameToId` | | [FS25-test] (used for learning); [FS22-src] |

There is no known way to inject input **before** binding resolution. Input is read by engine functions from devices
FS25 enumerated, and the hidden wheel is not among them. **[FS22-src]**, **[hyp]** for FS25.
