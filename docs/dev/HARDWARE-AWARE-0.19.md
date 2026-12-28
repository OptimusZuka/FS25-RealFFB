# 0.19 candidate: hardware-aware force, GPS authority, safety (branch `experimental/hardware-aware`)

Status: **local only, not committed, not compiled** (the PC with the compiler was offline and nothing may be pushed without
the author's authorisation). Nothing here is validated on hardware.

The technical report named in the brief (`FS25_RealFFB_RELATORIO_TECNICO_CENTRAGEM.md`) was not available in this session;
this work is based on the repository, the bench data of 1 Dec 2026 and the issues opened after 0.18.0.

## What the reports say (issues #5, #11, #12, #13, after 0.18.0)

| Report | Wheel | What happened | Finding |
|---|---|---|---|
| #11 / #12 guillouxcyril67-png | Thrustmaster T128 | Works after setting the force to 2 Nm by hand; "Manage HidHide automatically" must be off or a large black square appears; the GPS switches off because of wheel movements | The torque was **assumed 20 Nm**, so every force was about 1/9 of what was asked until set by hand. The GPS was cancelled by the app's take-over rule (below). The black square has no evidence yet (no log of that moment): not attributed to the HidHide CLI (it already runs with `CreateNoWindow`). |
| #13 Tarasovgg | MOZA R5 | Much better after tuning, still far from ETS2; D-pad arrows on the rim do not work; wants a brake sensitivity slider | D-pad: candidate for Learn Buttons & Pedals (numbering). Brake curve: feature request. |
| #13 Muecke74 | MOZA R5 **Pro** | Nothing centres, sliders change nothing | R5 Pro (6 Nm, launched July 2026) was not in the catalog: **assumed 20 Nm** -> forces at about 1/3. No log, so not confirmed. |
| #13 buzzdrone8-hash | MOZA R5 | With 0.18 the app "turns the R5 off" in Windows 11 and the buttons stop; fixed by turning off "Manage HidHide automatically" | While cloaked, HidHide hides the base from every program that is not on its allow list, including the maker's own software. Not reproduced; see HidHide below. |
| #5 Ramza87 | Thrustmaster T300 RS + another device | Bindings still wrong; with the front loader selected the wheels stop responding | T300 RS (044F:B66E) was unknown: assumed 20 Nm. Front loader: the mod uses the ROOT vehicle (`getCurrentVehicle`), so the cause is elsewhere: **needs that session's log**. |
| #5 andersfriedrich73-oss | Logitech G29 | 0.18.0 incl. the new options: every button works, no issues | Confirmed. |

## Changes (code, local)

### 1. Hardware identification (`devices.ini`, `MainForm.ApplyDeviceTorque`)
- **MOZA R5 Pro**: identified by the model token in the device name ("MOZA … R5 … Pro") = 6 Nm (mozaracing.com). Never taken for an R5, and the R5 is never taken for an R5 Pro. Its USB ID (346E:0004) turned out to be the R5's (issue #16), so until 0.19.1 it was still treated as an R5; from 0.19.2 the name decides within that ID.
- **044F:B696**: identified as "Thrustmaster T248 / T128 (same USB ID)" with **no torque**: Thrustmaster does not publish it and the ID is shared, so nothing is guessed.
- **044F:B66E T300 RS**: identified with **no torque** (not published).
- **Unknown torque -> the app asks, once per device**: "does not know the maximum force of … Choose your wheel model, or enter its torque, now?". The answer goes through the existing Calibrate force wizard, which already offers the model list and a manual torque.
  - The 20 Nm assumption stays as the safe value until then.
  - A value already confirmed by the user is never replaced.

### 2. Computed torque never with an unmeasured force sign (`MainForm.ChooseAdapter`)
- **Before:** `auto` switched to computed torque whenever spring/damper did not look usable, and a hand-chosen "torque" mode was always honoured. The sign defaulted to +1 when it had never been measured. The CSL DD's constant force is **inverted**, so that sign turns the centering into a push away from the centre.
- **Now:** torque mode is used only if *Measure my wheel* has measured the sign on this device. Otherwise condition effects are used, and the log says why.

### 3. Real input rate in computed torque (`DiTorqueAdapter`)
- The loop runs at about 500-1000 Hz, but the wheel reports new positions less often. A repeated reading used to count as "speed 0".
- Speed now comes from two **different** readings and the monotonic time between them. With no new reading for 30 ms, the speed decays.
- `NewSampleHz` (real new positions per second) is shown on the Hardware page and in the compatibility report, next to the loop rate.

### 4. GPS / AI authority (`FfbEngine.ApplyFollow`, mod `applyInput`, new option `FollowTakeOver`)
- **Before:** when the wheel lagged behind the GPS target for 0.5 s, the app concluded "the driver is holding it" and asked the game to switch the GPS off. A weak or mis-scaled base can never keep up, so the GPS kept switching off (#11). With "follow" off, the mod also kept sending the wheel's axis while the GPS steered, so any movement cancelled it.
- **Now:**
  - While the GPS / an AI worker steers, the game has authority, whether or not the wheel follows it.
  - The mod does not send the steering axis (AI: no inputs at all).
  - Manual steering comes back only when the game reports the GPS / AI off.
  - Taking over by turning the wheel is an **advanced option, off by default**. The game's own GPS / AI key keeps working.
  - Every authority change is logged by the mod (`[RealFFB] direcao: autoridade …`).

### 5. Force-chain diagnostics (`[chain]` line in the app log, every 30 s while driving)
The line shows:
- the tuning in use (global or vehicle profile, with its values);
- the peak torque and where it came from (catalog / user / **assumed**), the vendor FF % and the resulting scale;
- the cap;
- the adapter;
- the centering factor (with "centering off for this vehicle / option");
- the requested spring in Nm, the DirectInput magnitude and the percentage of the motor.

Every value is the force **requested**, not torque measured at the motor.

### 6. Tests (C#, not yet run)
- R5 Pro = 6 Nm by name, R5 = 5.5.
- B696 identified with no torque.
- T300 RS identified with no torque.
- A wheel that cannot follow the GPS never takes over by default.
- With the advanced option, take-over works.
- With follow off, the wheel is neither driven nor taking over.

## Simulation: condition effects vs computed torque (`tools/sim/torque_vs_conditions.py`)

![Simulation](../assets/torque-vs-conditions.svg)

- **Only the CSL DD model is fitted to real bench data** (6 measurements, `fit_bench.py`). The other three bases are labelled estimates.
- Computed torque used the brief's model: `-A·tanh(θ/W) - clamp(B·ω)`, with W = 20°, B = 0.004 Nm per °/s.
- Results on the measured CSL DD:

  | | Return from 296° to within 5° | Overshoot | Stops | Small corrections | Stop-and-go |
  |---|---|---|---|---|---|
  | Current condition mode | 2.1 s | 10° | 1° off | 0.21 Nm | none |
  | Computed torque | 3.3 s | 3° | about 3° off | 0.10 Nm | none |

- **Update rate (60 / 125 / 250 / 500 Hz real input, 4-16 ms delay) barely changed the result** for these gentle parameters. The loop frequency is not what limits the centering. The base's own damping is.
- Computed torque without damping overshoots heavily on a low-damping base (up to 139°).

**Decision:** keep condition effects as the default. That is the author's reference feel on the CSL DD, and nothing in the data shows computed torque is better for it. Computed torque stays an option for bases whose software attenuates condition effects (Pit House, True Drive sliders), now only with a measured sign.

The problems reported after 0.18 come from three places, not from the effect type:
- the **torque identification** (forces at 1/3 to 1/9);
- the **GPS authority**;
- **HidHide**.

## HidHide (investigated, not changed)
- The app turns the cloak on when it opens and off when it closes. The CLI runs hidden (`CreateNoWindow`) with a 5 s timeout.
- **What the installer hides:**
  - the wheel's HID nodes;
  - the xusb node, if there is one;
  - the USB container, but only if it is not shared with other functions (or if there is an xusb node).

  It never hides by vendor ID. The settings of other programs are kept and restored on uninstall.
- **What the cloak hides it from:** every program that is not on the HidHide allow list, including Pit House or the Thrustmaster panel. That fits "the R5 looks off while RealFFB is open", but it is not proven. Adding the maker's software to the allow list would be a fix, but it changes HidHide for another program: it needs the user's consent and a log first.
- **What is still needed:** a diagnostic report taken *while* the problem happens (System > Create diagnostic report). It lists the hidden entries and the allow list.

## Not done (needs hardware, a decision or more data)
- A new calibration wizard. The existing *Measure my wheel* (sign, friction, spring/constant/damper response, release trials) and *Calibrate force* (model, torque, vendor FF %) cover steps 1-7 of the brief. Auto mode now requires the measured sign. A single combined assistant is the next UI step.
- Time-limited constant-force effects renewed by the loop. The watchdog (150 ms) and the stale-input stop (150 ms request, 50 ms position) already zero the force; DirectInput effect duration support varies by driver.
- Low-speed tractors (5-15 km/h): no new data. The rules (parked = stays, centering grows with speed, Realistic Centering respects the class) are unchanged.
- The front-loader report (#5): needs the log.
- A brake sensitivity curve (#13): feature request.

## Physical checklist (short)
1. **Build:** compile `experimental/hardware-aware` (CI, after authorisation) and install.
2. **CSL DD:** drive as usual. The feel must be **unchanged**, because the condition mode and centering are untouched. Check that the `[chain]` line shows `peak 8.0 Nm (catalog)`.
3. **GPS:**
   - with "Wheel follows" on, start the GPS and do a headland turn without touching the wheel: the GPS must stay on;
   - nudge the wheel: it must stay on;
   - switch it off with the game key: manual steering must come back.
4. **Unknown wheel:** with a wheel not in the catalog, the torque question must appear once.
5. **Torque mode:** Hardware > Output mode = torque without having run Measure my wheel. The log must say "condition effects meanwhile".

## Pedais que a app não via (issue #14, Logitech MOMO Racing)

**Sintoma:** o joy.cpl mostra os três pedais a mexer, mas a linha "Axes" da app fica parada (`Y 0 Z 0 Rx 0 Ry 0 Rz 0 S0 -10000`) e o "Detetar" não encontra nada.

**Causa provável:** o formato de leitura principal pede os eixos por tipo (X, Y, Z, Rx, Ry, Rz, 2 sliders). Eixos que o driver expõe com outro tipo ficam de fora sem erro nenhum.

**Correção (`AllAxesReader.cs`):**
- Abre uma segunda ligação ao mesmo volante, só de leitura (não exclusiva, sem efeitos).
- O formato desta ligação é montado a partir da lista real de eixos (`EnumObjects`, instância exata).
- Os eixos extra ficam com os índices 8 em diante. O "Detetar", os pedais e a verificação "pedais desligados" passam a usar todos os eixos.
- O painel de diagnóstico ganha uma linha "All axes" com o nome e o valor de cada eixo.
- O log regista a lista completa ao abrir o volante, com nome e uso HID.

**Riscos e salvaguardas:**
- O force feedback não é tocado. Se a segunda ligação falhar, a app comporta-se exatamente como na 0.18.
- Um pedal gravado num eixo extra que não abra numa sessão posterior lê 0% (pedal solto), nunca meio pedal.
- Nos volantes em que os pedais já funcionavam, o "Detetar" continua a escolher o eixo padrão: em caso de empate, ganha o índice mais baixo.

**Teste físico necessário:**
1. Na CSL DD: confirmar que os pedais e o "Detetar" funcionam como antes e que o FFB não mudou.
2. No MOMO (Navigator64): enviar a linha "All axes" e repetir o "Detetar".

### 2.ª revisão (6 dez, noite)

**Identidade física dos eixos.** O formato principal passou a ser consultado (`GetObjectInfo` por offset, só leitura) para saber que eixos padrão existem e que objeto lê cada um. Um eixo extra que lê o mesmo objeto que um eixo padrão fica marcado como cópia (`DupOf`). Se o driver não responder para nenhum eixo, mantém-se o comportamento da 0.18 (todos os 8 contam).
- Um eixo padrão inexistente lê "indisponível". Um pedal ligado a ele dá 0, nunca o "meio pedal" que se via no MOMO.
- O "Detetar" nunca atribui o mesmo objeto físico a dois pedais, quer seja o eixo padrão ou a sua cópia.
- A identidade guardada de um eixo extra inclui o VID:PID do volante. A calibração de outro volante nunca é reaproveitada.

**Validade.** Cada eixo extra tem validade própria em cada leitura, e uma conversão falhada é sempre inválida. O estado (metadados, valores, validade e hora) é publicado num único objeto. A leitura principal só é marcada válida depois de os valores estarem copiados.

**Ponte.** Na primeira leitura falhada, os pedais vão logo a 0 (antes havia uma janela de 250 ms). O "segurar contra o GPS" é cancelado; a direção fica onde estava. Se a leitura parar por completo (por exemplo, com a janela bloqueada), a própria ponte põe os pedais a 0 ao fim de 300 ms. O batimento do mod Lua mostrava a idade da escrita, não a da leitura física, e por isso não protegia este caso.

**Detetar.** Guarda a geração do volante e é cancelado se o volante reabrir ou mudar. O pedal que está a ser calibrado envia 0 ao jogo. A caixa "Inverter" acertada pelo programa não grava as definições. Calibrações com menos de 200 unidades entre "solto" e "a fundo" dão 0. As do "Detetar" têm sempre pelo menos 2000, e as da 0.18 continuam iguais.

**Segunda ligação.** Deixou de alterar o intervalo dos eixos. Lê o intervalo original e a app faz a conversão. Já não muda nenhuma propriedade.

**Tab watch.** Regista o Tab do teclado e os botões do volante ligados a SWITCH_VEHICLE ou SWITCH_VEHICLE_BACK. Cada tentativa tem as suas próprias capturas, numa fila limitada a 24: no frame da pressão, no frame seguinte, aos 100 ms e aos 600 ms. Regista também:
- o caminho pelo qual o router executou a ação (native, planB, busy, none) e o motivo de um frame descartado;
- a soltura do botão;
- as mudanças de contexto e de veículo nos 2 s seguintes.

Os erros internos aparecem no log uma única vez e nunca param o router. **Limitação:** o mod corre depois do processamento de input do próprio jogo, por isso a captura "press" de um Tab do teclado já mostra o estado depois de o jogo o ter tratado.

**Limitação: pedais combinados.** Um único eixo para acelerador e travão não é suportado. O "Detetar" não deixa atribuir o mesmo eixo a dois pedais, e cada pedal tem um único sentido. O MOMO confirmado usa eixos separados. Esta limitação não é anunciada como suportada.
