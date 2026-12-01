# FS25 input system: what we know

This is a working knowledge base for the Input Router (`mod/FS25_RealFFBTelemetry/RealFFBInputRouter.lua`). Read it
before touching the router, so you don't have to redo the research.

Every statement here carries one evidence level:

| Tag | Meaning |
|---|---|
| **[FS25-doc]** | official FS25 LUADOC (gdn.giants-software.com, Script v1.20) |
| **[FS25-sig]** | FS25 function signatures (GIANTS Studio reference stubs) |
| **[FS25-mods]** | read by published FS25 mods |
| **[FS25-test]** | observed in our own in-game tests (log lines in `test-evidence.md`) |
| **[FS22-src]** | FS22 script source (community copy of GIANTS' documentation). Only a hint for FS25. |
| **[hyp]** | hypothesis, not confirmed |
| **[unknown]** | still unknown |

Files:

- `architecture.md` — the router end to end;
- `InputBinding.md` — the manager object;
- `InputEvent.md` — action events and the trigger rules;
- `Binding.md` — one player binding and its state;
- `contexts.md` — contexts and context changes;
- `device-mapping.md` — physical inputs to FS25 names (buttons, D-pad, pedals);
- `event-lifecycle.md` — order of processing per frame;
- `known-issues.md` — plan B, the Tab case, others;
- `compatibility.md` — wheels and editions;
- `test-evidence.md` — the real log lines everything above rests on.

FS25's own input scripts are packed in `dataS.gar` and are not readable. The GIANTS Studio reference copy has them
blank. The official FS25 LUADOC documents only `InputBinding:setContextEventsActive` in the Input category.
