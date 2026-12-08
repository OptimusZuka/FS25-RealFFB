// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// FS25 Real FFB - motor de force feedback.
// Componentes, todas derivadas da telemetria:
//   Centragem  : mola na base; rigidez e forca crescem com a velocidade e a massa;
//                reduzida em piso de menor aderencia e com as rodas no ar.
//   Amortecim. : amortecedor na base; estabilidade e peso, cresce com a velocidade.
//   Atrito     : atrito na base; direcao "pesada" parado/devagar, maior em veiculos pesados.
//   Pancadas   : forca constante a partir da diferenca de suspensao entre rodas do 1.o eixo
//                (ou da aceleracao de rolamento, se a suspensao nao estiver disponivel).
//   Textura    : seno cuja amplitude vem da energia de aceleracao vertical do chassis
//                (o piso irregular sente-se porque o chassis vibra, nao por tabela fixa).
//
// 0.13 (arquitetura universal): esta e a camada de FISICA. Devolve um ForceRequest em Nm e
// coeficientes normalizados (0..1), sem unidades nem tipos de DirectInput. A mistura final
// (multiplicador, ganho, limites, prioridades, limite de variacao) esta em Ffb/FfbMixer.cs e a
// traducao para o volante esta nos adaptadores (Devices/DirectInput/*). Ver docs/dev.
using System;

namespace FS25RealFFB
{
    internal sealed class FfbEngine
    {
        private double gain;
        private double bump;
        private double vertEnergy;
        private long lastSeq = -1;
        private double prevGameMs, prevHeave = double.NaN, prevHeaveRate, prevVz = double.NaN, prevVx = double.NaN;
        private double impactEnv, collEnv, joltPhase;
        private double bumpOut;   // pancada suavizada (todos os volantes; ataque mais lento nas engrenagens)
        // textura: ruido filtrado para a amplitude e a frequencia nao serem uma sinusoide perfeita
        private readonly Random rng = new Random();
        private double texNoise, texNoiseTarget, texNoiseT, texJitter;
        // motor: rpm suavizado (a telemetria chega a ~20 Hz) e media lenta para sentir aceleracoes
        private double rpmSm = double.NaN, rpmSlow = double.NaN;
        // 0.12: arranque do motor (motor de arranque + "pegar")
        private double crankT, catchEnv, crankPhaseN; private int lastMotorState = -1;
        private string engVeh = "";      // 0.15: veiculo a que o estado do motor diz respeito
        public const double MaxCrankSeconds = 6.0;   // 0.15: o motor de arranque nunca vibra mais do que isto
        public EngineProfile EngineType = EngineProfile.Default;   // 0.15: so para a interface/registo
        private int collSign, collCount;
        private double collLevel, collX, collZ, collDv;
        // historico curto da velocidade (m/s) para medir quanto ela mudou nos ultimos ~0,12 s
        private readonly double[] hVx = new double[16], hVz = new double[16], hT = new double[16];
        private int hN, hI; private string histVeh = "";
        public double WheelPos = double.NaN; // posicao bruta do volante (-1..1 do eixo), para moldar a centragem
        public double SentSteer;    // direcao que a app envia ao jogo (mesma convencao do volante)
        public double BrakeInput;   // pedal de travao 0..1 (para nao confundir travagem com embate)
        // 0.12: centragem realista. 1 = centra (normal); 0 = este veiculo nao centra na vida real (direcao
        // hidrostatica, articulada, rastos): sem mola, e o peso viscoso do orbitrol fica a qualquer velocidade.
        public double CenterFactor = 1.0;
        private double centerSm = 1.0;   // transicao suave (~0,5 s) ao trocar de veiculo ou de opcao

        // 0.20 (experimental, off by default): Advanced FFB (Ffb/AdvancedDetail.cs). With Advanced = false and the Lab
        // mask at its default, Update is identical to 0.19 (proven sample by sample in FfbTests.AdvancedFfbTest).
        public bool Advanced;
        public AdvSteer AdvSteerKind = AdvSteer.Assisted;
        public readonly AdvancedDetail Adv = new AdvancedDetail();
        public FfbLabMask Lab = new FfbLabMask();
        public double ClassicBumpNm, ClassicTextureNm, ClassicTextureHz, AdvTerrainNm;
        // 0.20 round 7 ("Advanced Structural"): measured tyre forces, redistributed vibration budget (Ffb/AdvancedR7.cs)
        public bool Structural;
        public readonly AdvancedR7 R7 = new AdvancedR7();
        public SteerKind SteerHw = SteerKind.Unknown;   // steering hardware (NOT the centering preference)
        public bool QuadHw;
        public double R7StructNm, R7DirNm;

        // 0.12.1: STOP/panico. Antes, depois do STOP o ganho descia em 0,25 s e a mola so podia baixar
        // ~2,4 Nm/s (limite de seguranca), e o ciclo voltava a ligar os efeitos logo a seguir: a centragem
        // demorava ate ~1 s a desaparecer. Agora tudo vai a zero no mesmo instante.
        public void Halt()
        {
            gain = 0; bump = 0; bumpOut = 0; kickSlow = 0; centerSm = CenterFactor;
            Following = false; TakeOver = false; followOverride = false; followTgt = double.NaN;
        }

        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
        private static bool Ok(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        private static double Roughness(string s)
        {
            switch (s)
            {
                case "road": return 0.12;
                case "hard": return 0.35;
                case "field": return 0.6;
                case "soft": return 0.45;
                case "snow": return 0.2;
                default: return 0.25;
            }
        }

        private static double SurfaceGrip(string s)
        {
            switch (s)
            {
                case "road": return 1.0;
                case "hard": return 0.9;
                case "field": return 0.75;
                case "soft": return 0.7;
                case "snow": return 0.55;
                case "water": return 0.5;
                case "air": return 0.15;
                default: return 0.9;
            }
        }

        public ForceRequest Update(TelemetryFrame f, double ageMs, bool enabled, double dt, Settings s)
        {
            ForceRequest o = new ForceRequest();
            bool fresh = f != null && ageMs < 300;
            bool active = fresh && f.Active;

            double target = (enabled && active) ? 1.0 : 0.0;
            // entrada suave: 0,3 s (0.10.0; era 1 s e somava-se ao arranque do motor no jogo -> "3 s ate vibrar",
            // relatado num G29). A mola continua limitada a ~2,4 Nm/s em Finish, por isso nao ha tranco.
            if (gain < target) gain = Math.Min(target, gain + dt / 0.3);
            else gain = Math.Max(target, gain - dt / 0.25);                // saida rapida: 0,25 s
            o.Gain = gain;

            if (!enabled) o.State = "FFB off";
            else if (!fresh) o.State = "waiting for FS25 telemetry";
            else if (!f.Active) o.State = "paused / out of vehicle";
            else o.State = "ACTIVE";

            if (f == null || !active)
            {
                if (Advanced) { Adv.Reset(); AdvTerrainNm = 0; R7.Reset(); R7StructNm = 0; R7DirNm = 0; }
                bump = 0; bumpOut = 0; kickSlow = 0;
                o.TextureHz = 10;
                Following = false; TakeOver = false; followOverride = false; followTgt = double.NaN; followFar = 0; followAge = 0;
                return o;
            }

            double v = Ok(f.Vz) ? Math.Abs(f.Vz) : (Ok(f.SpeedKmh) ? Math.Abs(f.SpeedKmh) / 3.6 : 0.0);
            double vRef = Math.Max(1.0, s.RefSpeedKmh / 3.6);
            double vn = Clamp(v / vRef, 0, 1);
            double massT = Ok(f.MassT) && f.MassT > 0.1 ? f.MassT : 5.0;
            double massF = Clamp(Math.Sqrt(massT / 8.0), 0.6, 1.5);
            double grip = SurfaceGrip(f.Surface);
            o.Grip = grip;
            o.SpeedKmh = v * 3.6; o.MassT = massT;

            // Centragem (alinhamento): so existe com o trator em andamento;
            // parado, o volante fica onde o deixar. Direcao hidraulica de trator = leve.
            // Direct drive: a centragem cresce mais cedo (plena a ~60% da velocidade de referencia) e
            // com mais rigidez, para o volante voltar ao centro a andar em ~1 s, como num trator real.
            // Logitech: curva da 0.6.2, ja validada pelo utilizador.
            // 0.16 (DD): a mola cresce ate a velocidade de referencia (antes plena a 40% dela, ~12 km/h): a
            // centragem de um veiculo real fica mais firme com a velocidade, devagar em manobra.
            double speedF = s.GearDriven ? Math.Pow(Clamp((v - 0.4) / vRef, 0, 1), 0.7)
                                         : Math.Pow(Clamp((v - 0.4) / vRef, 0, 1), 0.5);
            // Rigidez da mola (DD) com rampa propria e mais rapida: a rigidez define a forca PERTO do
            // centro; a saturacao (SpringNm) define o peso maximo numa curva longa.
            double stiffF = Math.Sqrt(Clamp((v - 0.4) / (0.3 * vRef), 0, 1));
            o.SpringNm = s.MaxNm * s.Center * (s.GearDriven ? 0.6 : 0.65) * speedF * Math.Sqrt(massF) * grip;
            // Rigidez tambem a zero quando parado: alguns drivers tratam saturacao 0 como "sem limite",
            // o que puxava o volante para o centro com o trator parado.
            // DD: antes a rigidez (~0,28 a 10 km/h) so atingia a forca maxima com ~80 graus de volante
            // fora do centro; nos ultimos 30-40 graus quase nao havia forca e o volante "morria" a meio
            // caminho -> trajetoria imprevisivel. Agora a forca maxima chega a ~35-45 graus e a forca
            // perto do centro e ~2,5x maior; o peso maximo (saturacao) fica igual.
            o.SpringK = s.GearDriven ? (0.15 + 0.45 * vn) * speedF
                                     : Clamp((0.5 + 0.4 * vn) * stiffF, 0, 1);

            // Comportamento pedido (e o de um carro real): o volante volta ao centro a medida que
            // o veiculo rola, com forca proporcional a velocidade; parado, nao volta.
            // O centro e sempre o volante direito (o seguimento de trajetoria prendia o volante).
            o.SpringOffset = 0;

            // 0.12: centragem realista (ver CenteringRules). A forca maxima da mola ja esta limitada a
            // ~2,4 Nm/s em Finish; o fator tambem muda devagar para nao haver salto de rigidez.
            centerSm += Clamp(Clamp(CenterFactor, 0, 1) - centerSm, -dt / 0.5, dt / 0.5);
            o.SpringNm *= centerSm;
            o.SpringK *= centerSm;
            // 0.18: FS25's own force-feedback formula (Drivable.lua: grows with the wheel angle, full from 17 km/h, none
            // under 2 km/h), captured from the game, sets the centering force far from the centre; near the centre the
            // app's request stays (the game's force there is below the base's static friction: alone it leaves the
            // wheel 15-20 deg off). force 1 = the base's peak torque, as a game would send it. Limits applied later.
            if (s.NewCentering && !s.GearDriven && f.HasGameFfb && Ok(f.GameFfbForce) && f.GameFfbForce > 0)
            {
                // force 1 = the user's maximum force (Maximum force slider), not the base's peak: at the base's
                // peak (8 Nm) the game's formula was far too heavy (tested 01/12/2026)
                o.GameSpringNm = Clamp(f.GameFfbForce, 0, 1.5) * s.MaxNm * centerSm;
                o.SpringNm = Math.Max(o.SpringNm, o.GameSpringNm);
            }
            double noCenter = 1 - centerSm;

            // 0.20 R7: measured contact forces of the steered pair (before the bumps: valid data replaces the road bump)
            bool r7On = Advanced && Structural && !f.MpClient && !f.ContactUnknown && !(R7.P.OnlyNonCenter && CenterFactor >= 0.5);
            double r7Trans = 0;
            if (r7On)
            {
                int rl, rr;
                R7.SteeredPair(f, out rl, out rr);
                double fl = TyreAt(f, rl), fr = TyreAt(f, rr);
                double lp;
                AdvancedR7.Transmission(SteerHw, QuadHw, out r7Trans, out lp);
                R7.Step(dt, fl, fr, v, s.GearDriven, r7Trans, lp, CenterFactor >= 0.5);
            }
            else if (Advanced) R7.Reset();
            bool r7Valid = r7On && R7.Valid;

            // Direcao hidraulica (orbitrol) parado ou quase parado: o volante nao centra, mas tem peso
            // viscoso (o oleo a passar na valvula) e o pneu arrasta no chao. Plena ate ~1 km/h e some
            // de forma suave ate ~11 km/h: parado sente-se o mesmo peso que a 1 km/h, sem "desligar".
            // DD: o peso de parado some ate ~4 km/h (antes ~11 km/h). O log mostrou que a 4-10 km/h, onde
            // se manobra quase sempre, amortecimento+atrito (~0,45 Nm) igualavam a centragem: o volante
            // pesava a virar, parava a meio a voltar, e o atrito comia a textura do piso.
            double hx = s.GearDriven ? Clamp((v - 0.3) / 2.7, 0, 1) : Clamp((v - 0.3) / 0.9, 0, 1);
            double hyd = 1 - hx * hx * (3 - 2 * hx);
            // sem centragem (orbitrol): o peso viscoso da valvula nao depende da velocidade
            hyd = Math.Max(hyd, noCenter);

            // Amortecimento (viscoso): base + direcao hidraulica a baixa velocidade
            o.DamperNm = s.MaxNm * s.Damping * (0.3 + 0.7 * vn)
                       + s.MaxNm * s.Friction * (s.GearDriven ? 1.15 : 0.6) * hyd * massF;
            o.DamperK = (Clamp(s.Damping * (0.3 + 0.5 * vn)
                       + s.Friction * (s.GearDriven ? 2.8 : 0.8) * hyd, 0, 1));

            // Atrito: pneu a arrastar no chao. Nos volantes com engrenagens o peso parado vem sobretudo
            // do amortecimento, porque um atrito forte "come" a vibracao do motor nas engrenagens.
            // Atrito seco e o que torna a direcao "pegajosa" e pesada e come as forcas pequenas (a centragem
            // perto do centro, a textura). Como no ETS2: pouco atrito, e nenhum a velocidade de cruzeiro.
            // Logitech (0.9.7): metade do atrito seco a andar (0.25 -> 0.12). Licao dos testes na Fanatec: o atrito a
            // andar prende o volante e come forcas pequenas; num volante com engrenagens fica uma parte, porque
            // as engrenagens ja tem atrito proprio mas o G29 sem nenhum fica "solto". Parado: igual.
            o.FrictionNm = s.MaxNm * s.Friction * ((s.GearDriven ? 0.12 : 0.15) * (1.0 - vn) + (s.GearDriven ? 0.2 : 0.3) * hyd) * massF;
            if (!s.GearDriven)
            {
                // Perfil direct drive (0.9): a andar NAO ha atrito seco. Testes de 2026-11-08: atrito e
                // amortecimento somados ao Natural Damper da base eram a origem do peso e do retorno lento;
                // o atrito, alem disso, prende o volante (retorno aos solavancos). Parado (< ~1 km/h) fica o
                // atrito do "Peso parado", para o volante nao rodar sozinho.
                double sx = Clamp((v - 0.1) / 0.3, 0, 1);
                o.FrictionNm = s.MaxNm * s.Friction * 0.45 * Math.Max(1 - sx * sx * (3 - 2 * sx), noCenter) * massF;
                // A andar, o amortecimento principal e o da propria base (NDP, 50% de fabrica). A app so
                // acrescenta 30% do seu, para nao somar resistencia por cima (testado: NDP 50 + app 8% =
                // pesado e lento). Parado, o amortecimento hidraulico fica igual.
                double hydPart = s.MaxNm * s.Friction * 0.6 * hyd * massF;
                o.DamperNm = (o.DamperNm - hydPart) * 0.3 + hydPart;
                o.DamperK *= 0.3 + 0.7 * hyd;
            }

            if (s.GearDriven)
            {
                // A andar: menos amortecimento para o volante voltar ao centro mais depressa.
                // (0.12.1: nao num veiculo sem centragem - ai o volante nao volta, e o peso do orbitrol fica.)
                o.DamperK *= 1 - 0.4 * vn * (1 - noCenter);
            }

            // 0.12.1 (centragem realista): motor desligado = sem bomba de direcao. Na direcao hidrostatica o
            // orbitrol passa a funcionar como bomba manual (o volante fica muito pesado, ~3x); na direcao
            // mecanica perde-se a assistencia (~2x). So com a opcao ligada, para nao mudar quem nao a usa.
            if (s.RealisticCentering && f.HasEngine && !f.EngineOn)
            {
                double k = 2.0 + noCenter;
                o.FrictionNm *= k; o.DamperNm *= k;
                o.DamperK = Math.Min(1.0, o.DamperK * k);
            }

            // Pancadas, buracos e choques (tudo a partir de dados medidos a cada amostra nova):
            //  - torcao: diferenca de velocidade de suspensao esquerda/direita do 1.o eixo -> puxao lateral
            //  - buraco/lomba: variacao brusca da compressao media do 1.o eixo -> "tum" curto no volante
            //  - choque: desaceleracao longitudinal/lateral acima do que o trator consegue fazer sozinho
            if (f.Seq != lastSeq)
            {
                lastSeq = f.Seq;
                double fdt = prevGameMs > 0 ? (f.GameTimeMs - prevGameMs) / 1000.0 : 0;
                prevGameMs = f.GameTimeMs;

                // 0.18: only the FAST part of the left/right suspension (or roll) signal is a bump. The slow part is the
                // body rolling because the wheel is turned; fed back to the wheel it formed a loop wheel -> roll -> torque
                // -> wheel that swung the released wheel ~180 deg each way in a truck (seen on a CSL DD, Dec 2026).
                double rawKick = f.Susp.Length >= 2 && Math.Abs(f.SuspSpreadRate) > 1e-6 ? f.SuspSpreadRate / 0.25 : f.RollAcc / 3.0;
                double kdt = Clamp(fdt, 0, 0.2);
                kickSlow += (rawKick - kickSlow) * Clamp(kdt / KickHpTau, 0, 1);
                double kick = Clamp(rawKick - kickSlow, -1, 1);
                if (Math.Abs(kick) < 0.04) kick = 0;
                if (Math.Abs(kick) > Math.Abs(bump)) bump = kick;

                if (fdt > 0.002 && fdt < 0.2)
                {
                    if (f.Susp.Length >= 2 && Ok(f.Susp[0]) && Ok(f.Susp[1]))
                    {
                        double heave = (f.Susp[0] + f.Susp[1]) * 0.5;
                        double heaveRate = Ok(prevHeave) ? (heave - prevHeave) / fdt : 0;
                        double jerk = Math.Abs(heaveRate - prevHeaveRate);
                        prevHeave = heave; prevHeaveRate = heaveRate;
                        if (jerk > 0.15) impactEnv = Math.Max(impactEnv, Clamp(jerk / 0.8, 0.2, 1));
                    }
                    // 0.15: cliente multijogador: a velocidade chega aos degraus pela rede (saltos de ~10 km/h
                    // varias vezes por segundo, medidos num relatorio real). Isso nao e um embate: a deteccao de
                    // embates pela velocidade fica desligada nessa sessao (limitacao documentada).
                    if (!f.MpClient && Ok(f.Vz) && Ok(prevVz) && Ok(f.Vx) && Ok(prevVx))
                    {
                        // 0.9.9: embate medido pela VARIACAO DE VELOCIDADE numa janela curta (~0,12 s), nao pela
                        // aceleracao de uma so amostra. Um embate tira >= 7 km/h em ~0,1 s (> 16 m/s2 de media);
                        // uma travagem, mesmo a fundo, fica abaixo de ~8 m/s2 e o "encaixe" final na paragem
                        // (o jogo poe a velocidade a zero de uma vez) e sempre < 2 m/s. Na 0.9.8 bastava um salto
                        // numa amostra, e esse encaixe ou o ruido da telemetria disparavam o embate ao travar.
                        double tS = prevGameMs;   // instante desta amostra (ms de jogo)
                        // troca de veiculo: as velocidades anteriores sao de outro veiculo -> recomeca o historico
                        string veh = f.Vehicle ?? "";
                        if (veh != histVeh) { hN = 0; histVeh = veh; }
                        hVx[hI] = f.Vx; hVz[hI] = f.Vz; hT[hI] = tS; hI = (hI + 1) % hVx.Length; if (hN < hVx.Length) hN++;
                        int best = -1;
                        for (int k = 0; k < hN; k++)
                        {
                            double age = (tS - hT[k]) / 1000.0;
                            if (age >= 0.06 && age <= 0.14 && (best < 0 || hT[k] < hT[best])) best = k;
                        }
                        if (best >= 0)
                        {
                            double dz = f.Vz - hVz[best], dx = f.Vx - hVx[best];
                            double dv = Math.Sqrt(dz * dz + dx * dx);
                            double need = BrakeInput > 0.15 ? 2.6 : 2.0;   // m/s (7 km/h; 9,4 km/h a travar)
                            if (dv > need)
                            {
                                double lvl = Clamp(dv / 6.0, 0.3, 1);
                                // novo embate (nao a cauda do anterior): regista onde foi, para o desenho.
                                // A velocidade muda no sentido contrario ao ponto de embate: (-dx, -dz).
                                if (collEnv < 0.25) { collCount++; collLevel = lvl; collDv = dv; collX = -dx / dv; collZ = -dz / dv; }
                                else if (lvl > collLevel) collLevel = lvl;
                                collEnv = Math.Max(collEnv, lvl);
                                collSign = Math.Abs(dx) > 1 ? Math.Sign(dx) : (collSign == 0 ? 1 : -collSign);
                            }
                        }
                    }
                }
                prevVz = f.Vz; prevVx = f.Vx;

                double a = Ok(f.VertAcc) ? f.VertAcc : 0;
                vertEnergy += (a * a - vertEnergy) * 0.15;
            }
            bump *= Math.Exp(-dt / 0.08);
            impactEnv *= Math.Exp(-dt / 0.09);
            collEnv *= Math.Exp(-dt / 0.16);
            joltPhase += dt * 2 * Math.PI * (s.GearDriven ? 9.0 : 16.0);
            if (joltPhase > 2 * Math.PI) joltPhase -= 2 * Math.PI;
            double jolt = s.Bumps * s.MaxNm * (0.35 * impactEnv * Math.Sin(joltPhase)
                        + (s.GearDriven ? 0.8 : 1.2) * collEnv * (0.6 * collSign + 0.4 * Math.Sin(joltPhase * 0.7)));
            // 0.12.1: sem ligacao mecanica (hidrostatica/articulada) os solavancos das rodas nao chegam ao
            // volante (nao ha "coice" da direcao); so os embates fortes, que abanam a cabine toda.
            double road = s.Bumps * s.MaxNm * 0.6 * bump * (1 - 0.8 * noCenter);
            // 0.18: road bumps are texture, not steering. Up to ~1.1 Nm (Bumps 0.6 x 3 Nm) they were as large as
            // the whole centering force (trace 01/12/2026: +-0.8..1.4 Nm at 30-45 km/h in a truck): the wheel stopped,
            // went on, or was pushed away from the centre at random. Capped to 0.5 Nm x Bumps (0.3 Nm at 0.6).
            // Collisions (jolt) keep their force.
            if (!s.GearDriven) road = Clamp(road, -0.5 * s.Bumps, 0.5 * s.Bumps);
            // 0.20 R7: non-reactive steering: the one-sided road push is not physical; mechanical: replaced only when the
            // measured directional reaction takes its place (never both)
            if (r7Valid && (r7Trans == 0 || R7.P.ReplaceMech)) road = 0;
            o.BumpNm = (road + jolt * (1 - 0.4 * noCenter)) * (s.InvertBumps ? -1 : 1);
            o.CollCount = collCount; o.CollDv = collDv; o.CollLevel = collLevel; o.CollX = collX; o.CollZ = collZ;
            // Logitech: os efeitos sao relativos a forca maxima, por isso num G29 (2,2 Nm) as pancadas
            // chegavam perto do maximo do volante e soavam brutas. Testado pelo utilizador: ~30-40% fica bem.
            if (s.GearDriven) o.BumpNm *= 0.4;
            {
                // A telemetria chega a ~20 Hz: sem filtro cada pancada e um degrau de forca, que numa
                // base direct drive soa a "clique" digital e nas engrenagens a "pancada seca".
                // Subida rapida (DD ~12 ms, engrenagens ~35 ms) e descida curta; a amplitude mantem-se.
                bool rising = Math.Abs(o.BumpNm) > Math.Abs(bumpOut);
                double tau = s.GearDriven ? (rising ? 0.035 : 0.06) : (rising ? 0.012 : 0.03);
                bumpOut += (o.BumpNm - bumpOut) * Clamp(dt / tau, 0, 1);
                o.BumpNm = bumpOut;
            }

            // Textura do piso = rugosidade da classe de piso (aproximacao) + vibracao vertical medida.
            // Asfalto: zumbido dos tacos do pneu agricola (frequencia = rotacao da roda x ~38 tacos).
            // Terra/campo: ondulacao mais grossa e de frequencia mais baixa.
            double rms = Math.Sqrt(Math.Max(0, vertEnergy));
            // 0.15: piso desconhecido (cliente multijogador): o jogo nao diz que piso e -> sem textura inventada.
            double rough = f.ContactUnknown ? 0 : Roughness(f.Surface);
            // raiz: a baixa velocidade (2-5 km/h no campo) ja se sente o piso, sem esperar pelos 15 km/h
            double sf = Math.Sqrt(Clamp(v / 4.0, 0, 1));
            // Piso real nao e uniforme: ruido aleatorio filtrado (~0,15 s) modula a amplitude.
            // Asfalto quase constante; terra/campo bem irregulares (torroes, sulcos, pedras).
            texNoiseT -= dt;
            if (texNoiseT <= 0) { texNoiseTarget = rng.NextDouble() * 2 - 1; texNoiseT = 0.08 + rng.NextDouble() * 0.12; }
            texNoise += (texNoiseTarget - texNoise) * Clamp(dt / 0.06, 0, 1);
            double depth = f.Surface == "road" ? 0.15 : (f.Surface == "snow" ? 0.25 : 0.45);
            double mod = 1.0 + depth * texNoise;
            o.TextureNm = f.ContactUnknown ? 0 : s.Texture * s.MaxNm * 0.3 * mod * (rough * sf + 0.5 * Clamp(rms / 2.0, 0, 1) * Clamp(v / 1.0, 0, 1));
            if (s.GearDriven) o.TextureNm *= 0.4;
            else o.TextureNm *= 1.3;   // DD: mais informacao do piso (sem o atrito a come-la)
            double hz;
            if (f.Surface == "road") hz = Clamp(v / (2 * Math.PI * 0.85) * 38.0, 5, 60);
            else
            {
                hz = s.GearDriven ? Clamp(5 + v * 1.0, 5, 14) : Clamp(6 + v * 1.5, 6, 25);
                // fora de estrada a frequencia varia +-12% com o mesmo ruido (passo de 1 Hz para nao
                // reenviar parametros ao volante a cada ciclo)
                texJitter += (texNoise - texJitter) * Clamp(dt / 0.25, 0, 1);
                hz = Math.Round(hz * (1.0 + 0.12 * texJitter));
                if (hz < 4) hz = 4;
            }
            o.TextureHz = hz;

            // 0.20 Advanced: kingpin torque of the front tyres from the ground under each one, and (Enhanced) the
            // texture following that ground. Computed here, added to the constant force after the ducking below, so the
            // texture is ducked by Classic's bumps only, as before.
            ClassicBumpNm = o.BumpNm; ClassicTextureNm = o.TextureNm; ClassicTextureHz = o.TextureHz;
            double advTerr = 0;
            if (Advanced && !Structural)
            {
                if (!f.ContactUnknown && !f.MpClient)
                {
                    int li, ri;
                    AdvancedDetail.FrontPair(f, out li, out ri);
                    double trans, lpHz;
                    AdvancedDetail.Steer(AdvSteerKind, out trans, out lpHz);
                    trans *= 1 - noCenter;
                    double vs = Ok(f.Vz) ? f.Vz : v;   // signed: reversing goes back over the same ground
                    advTerr = Adv.Step(vs, dt, WheelRough(f, li), WheelRough(f, ri), trans, lpHz, s.MaxNm, s.GearDriven);
                    if (Adv.P.Enhanced)
                    {
                        o.TextureNm *= Adv.EnhAmp;
                        o.TextureHz = Clamp(Math.Round(o.TextureHz * Adv.EnhFreq), 4, 60);
                    }
                }
                else Adv.Reset();
                if (!Lab.Terrain) advTerr = 0;
                AdvTerrainNm = advTerr;
            }
            R7StructNm = 0; R7DirNm = 0;
            if (r7Valid)
            {
                double mount = SteerHw == SteerKind.Mechanical && !QuadHw ? 0.7 : 1.0;
                R7StructNm = s.Texture * s.MaxNm * mount * R7.Structural;
                R7DirNm = s.Bumps * s.MaxNm * R7.Directional;
                if (s.GearDriven) { R7StructNm *= 0.4; R7DirNm *= 0.4; }
                if (!Lab.Terrain) { R7StructNm = 0; R7DirNm = 0; }
                o.TextureNm *= R7.BgScale;
            }

            // Motor: vibracao a frequencia de combustao (6 cilindros, 4 tempos: rpm/20 Hz),
            // um pouco mais forte com carga; parado e ao ralenti sente-se melhor.
            // 0.12: o jogo so poe o motor "ligado" e da rotacoes no fim da sequencia de arranque (~2-3 s).
            // Antes o volante ficava mudo esse tempo. Agora, mal a chave roda (estado "a arrancar"), sente-se o
            // motor de arranque: sacudidelas irregulares a ~9-12 Hz (as compressoes dos cilindros), e quando o
            // motor pega, um esticao curto que assenta no ralenti.
            // 0.15: troca de veiculo -> o estado do motor anterior nao conta (sem "pegou" falso ao entrar num
            // veiculo com o motor ja ligado; sem restos do arranque do veiculo anterior).
            string ev = f.Vehicle ?? "";
            if (ev != engVeh) { engVeh = ev; lastMotorState = -1; catchEnv = 0; crankT = 0; rpmSm = double.NaN; rpmSlow = double.NaN; }
            EngineProfile ep = EngineProfile.For(f.Category);
            EngineType = ep;
            bool cranking = f.MotorState == 2 && crankT < MaxCrankSeconds;   // (mesmo que o jogo ja diga "ligado": ainda nao ha rotacoes)
            if (f.MotorState == 3 && lastMotorState == 2) catchEnv = 1.0;   // pegou
            if (f.MotorState >= 0) lastMotorState = f.MotorState;
            catchEnv *= Math.Exp(-dt / 0.25);
            crankT = f.MotorState == 2 ? crankT + dt : 0;
            // ate as rotacoes chegarem: ralenti assumido para nao haver um buraco entre "pegou" e as primeiras rotacoes
            double rpmIn = Ok(f.Rpm) && f.Rpm > 200 ? f.Rpm : (f.EngineOn ? 750.0 : double.NaN);
            // 0.15: arranque com intensidade propria ("Engine start"), separada da vibracao do motor, e escalada pela
            // montagem do motor (trator sente-se muito, camiao/pickup pouco). Valores por omissao iguais aos da 0.12
            // num trator (EngineStart 0.70 x 0.39 = 0.275 Nm em direct drive).
            double startAmp = s.EngineStart * ep.Mount;
            if (cranking)
            {
                rpmSm = double.NaN; rpmSlow = double.NaN;
                // irregular: a amplitude pulsa com cada compressao (~2,5 por segundo por cilindro "dificil")
                crankPhaseN += dt * 2 * Math.PI * 2.6;
                double pulse = 0.65 + 0.35 * Math.Abs(Math.Sin(crankPhaseN));
                double rampIn = Clamp(crankT / 0.15, 0, 1);
                o.EngineNm = startAmp * (s.GearDriven ? 0.45 : 0.39) * pulse * rampIn;
                double chz = (s.GearDriven ? 9.0 : 11.0) + 1.5 * Math.Sin(crankPhaseN * 0.37);
                o.EngineHz = Math.Round(chz);
            }
            else if (f.EngineOn && Ok(rpmIn))
            {
                double rpmF = rpmIn;
                double load = Ok(f.EngineLoad) ? Clamp(f.EngineLoad, 0, 1) : 0.3;
                // rpm suavizado: a telemetria vem aos degraus (~20 Hz); assim a frequencia sobe e desce
                // de forma continua ao acelerar, como num motor real
                if (!Ok(rpmSm)) { rpmSm = rpmF; rpmSlow = rpmF; }
                rpmSm += (rpmF - rpmSm) * Clamp(dt / 0.08, 0, 1);
                rpmSlow += (rpmSm - rpmSlow) * Clamp(dt / 0.5, 0, 1);
                double rpmN = Clamp((rpmSm - 850.0) / (2200.0 - 850.0), 0, 1);
                // acelerar em vazio ("dar gas" parado) sacode o trator: reacao de binario
                double rev = Clamp((rpmSm - rpmSlow) / 400.0, 0, 1);
                // Amplitude em Nm: ralenti ja se sente numa base de 8 Nm (~0,15 Nm com o slider a 50%),
                // cresce com as rotacoes e a carga; em andamento o piso e o volante abafam um pouco.
                // Parado o motor domina (cabine e coluna vibram com o trator imovel); em andamento o piso
                // e o rolamento mascaram-no: 1,3x parado, a cair ate 0,4x a partir de ~14 km/h.
                double engMove = 1.3 - 0.9 * Clamp(v / 4.0, 0, 1);
                o.EngineNm = s.Engine * ep.Mount * (0.30 + 0.25 * rpmN + 0.20 * load + 0.25 * rev) * engMove;
                // frequencia de combustao (aproximacao 6 cilindros, 4 tempos: rpm/20 Hz): ralenti ~42 Hz, 2200 rpm ~110 Hz
                double ehz = Clamp(rpmSm / 20.0, 15, 150);
                if (s.GearDriven)
                {
                    // Engrenagens: frequencia mais baixa (ralenti ~17 Hz, regime alto ~44 Hz).
                    // 0.15.1: amplitude bem menor. A 0.12 usava uma base de 0,9 (ralenti ~0,6 Nm com o slider a
                    // 50 %), pensada para passar a folga das engrenagens; com o pico certo (G27 2,5 Nm) isso era
                    // ~25-30 % do motor a inverter 15-20 vezes por segundo: as engrenagens batiam e o volante
                    // ficava "extremamente barulhento" parado (relato de um G27). Agora ~0,2 Nm no ralenti.
                    o.EngineNm = s.Engine * ep.Mount * (0.30 + 0.20 * rpmN + 0.10 * load + 0.15 * rev) * engMove;
                    ehz = Clamp(rpmSm / 50.0, 14, 45);
                }
                ehz = Math.Round(ehz);
                o.EngineHz = ehz;
                // 0.15: motor acabou de pegar: o bloco balanca nos apoios (baixa frequencia, ~10 Hz) e assenta no
                // ralenti em ~0,3 s. Antes era um reforco a frequencia do ralenti (sentia-se um "zumbido" forte).
                if (catchEnv > 0.02)
                {
                    double rock = startAmp * (s.GearDriven ? 0.40 : 0.43) * catchEnv;
                    if (catchEnv > 0.35) { o.EngineNm = Math.Max(o.EngineNm, rock); o.EngineHz = s.GearDriven ? 9 : 10; }
                    else o.EngineNm += rock * 0.5;
                }
            }
            else { rpmSm = double.NaN; rpmSlow = double.NaN; }

            // Mistura: os efeitos nao se devem empilhar (era o "tudo ao mesmo tempo" que embrulhava a
            // sensacao). Como o ouvido num carro, o volante destaca o evento mais forte:
            //  - durante uma pancada a textura e o motor baixam ate metade (a pancada le-se limpa);
            //  - quando o piso vibra, o motor recua para segundo plano (fica a ~40% em piso forte).
            double duck = Clamp(Math.Abs(o.BumpNm) / (0.3 * Math.Max(0.5, s.MaxNm)), 0, 1);
            o.TextureNm *= 1 - 0.5 * duck;
            o.EngineNm *= 1 - 0.5 * duck;
            if (o.TextureNm + o.EngineNm > 1e-6) o.EngineNm *= 1 - 0.6 * o.TextureNm / (o.TextureNm + o.EngineNm);

            if (Advanced && advTerr != 0) o.BumpNm += advTerr * (s.InvertBumps ? -1 : 1);
            if (r7Valid) o.BumpNm += (R7StructNm + R7DirNm) * (s.InvertBumps ? -1 : 1);
            if (!Lab.IsDefault) { if (!Lab.Bumps) o.BumpNm -= ClassicBumpNm; Lab.Apply(o); }

            ApplyFollow(f, o, s, dt);
            return o;
        }

        // 0.20 R7: contact force of one wheel, NaN when unknown or without ground contact
        private static double TyreAt(TelemetryFrame f, int i)
        {
            if (f.TyreLoad == null || i < 0 || i >= f.TyreLoad.Length) return double.NaN;
            if (f.WheelContact != null && i < f.WheelContact.Length && !f.WheelContact[i]) return double.NaN;
            return f.TyreLoad[i];
        }

        // 0.20: ground class under one wheel (per-wheel surface from the mod; "air" when it has no contact)
        private static double WheelRough(TelemetryFrame f, int i)
        {
            if (f.WheelSurf != null && i >= 0 && i < f.WheelSurf.Length && f.WheelSurf[i] != null) return TerrainNoise.Roughness(f.WheelSurf[i]);
            return TerrainNoise.Roughness(f.Surface);
        }

        // ------------------------------------------------------------------ 0.11: seguir a IA / o GPS
        // Quando um trabalhador de IA (ou Courseplay/AutoDrive) ou o GPS do jogo conduz, o volante roda
        // sozinho para o angulo de direcao do jogo: mola com o centro no alvo, rigidez maxima, forca
        // limitada a 2 Nm (e ao "Maximum force"), sem atrito. Pancadas, piso e motor continuam.
        // 0.11.2: o trace de 2026-11-09 mostrou o volante a ir atras do alvo a ~0,45 do eixo/s (o alvo anda ate
        // 1,0/s numa curva de cabeceira) com 0,15-0,65 de atraso -> a 0.11.1 achava que era o condutor e
        // dispensava a IA sozinha. Agora so conta como "assumir" se o volante NAO estiver a avancar para o
        // alvo: parado (seguro) ou a fugir dele (virado ao contrario). Atrasado mas a caminho = seguir.
        // Tambem: menos amortecimento proprio (era 2500 e travava o volante) e forca ate 2,5 Nm.
        // Tomar o controlo: segurar ou virar o volante longe do alvo (> ~80 graus durante 0,5 s). O volante
        // deixa logo de seguir e a app pede ao mod para devolver o trator ao condutor (0.11.1): a IA e
        // dispensada, o GPS e desligado. (0.11.0: com a IA o volante so parava 3 s e voltava a seguir.)
        // O alvo move-se no maximo 1,5 do eixo por segundo (sem trancos).
        private double kickSlow; private const double KickHpTau = 0.1;   // bump high-pass (s)
        public bool Following;          // lido pela MainForm (ponte: o mod nao envia a direcao)
        public bool TakeOver;           // o condutor assumiu: o mod para a IA / desliga o GPS
        private bool followOverride;
        private double followTgt = double.NaN, followFar, followClearT, followAge, followPrevPos = double.NaN, followVel;
        private const double FollowNm = 2.5, FollowSlew = 1.5, FollowGrabErr = 0.15, FollowGrabSec = 0.5, FollowProgress = 0.12;

        private void ApplyFollow(TelemetryFrame f, ForceRequest o, Settings s, double dt)
        {
            bool auto = s.FollowAuto && f.Auto != 0 && Ok(f.Steer) && Ok(WheelPos) && gain > 0.01;
            if (!auto)
            {
                Following = false; TakeOver = false; followOverride = false; followTgt = double.NaN; followFar = 0; followClearT = 0; followAge = 0;
                followPrevPos = double.NaN; followVel = 0;
                return;
            }
            // Medido no trace de 2026-11-09: direcao no jogo = -(direcao enviada); enviada = posicao x sensibilidade (x -1 se invertida)
            double k = s.SteerSens * (s.SteerInvert ? -1 : 1);
            double tgt = Clamp(-f.Steer / k, -1, 1);
            if (!Ok(followTgt)) followTgt = WheelPos;     // comeca onde o volante esta
            double step = FollowSlew * dt;
            followTgt += Clamp(tgt - followTgt, -step, step);

            // 0.19: the game has authority over the steering while the GPS / AI drives. The wheel lagging behind the
            // target is NOT taken as the driver holding it (a weak or mis-scaled base simply cannot keep up, and the
            // old rule then switched the GPS off: issue #11, T128). Taking over by turning the wheel is an advanced
            // option (FollowTakeOver); otherwise the driver uses the game's own GPS / AI key.
            if (!followOverride && s.FollowTakeOver)
            {
                // nos primeiros 1,5 s a forca ainda esta a subir (limite de 2,4 Nm/s): o volante pode ir
                // atrasado sem ser o condutor a segurar
                followAge += dt;
                // velocidade do volante (eixo/s), filtrada ~60 ms
                double vNow = Ok(followPrevPos) && dt > 0 ? (WheelPos - followPrevPos) / dt : 0;
                followPrevPos = WheelPos;
                followVel += (vNow - followVel) * Clamp(dt / 0.06, 0, 1);
                double e = followTgt - WheelPos;                           // quanto falta ate ao alvo
                double progress = followVel * Math.Sign(e);                // > 0: a caminho do alvo
                bool held = Math.Abs(e) > FollowGrabErr && progress < FollowProgress;
                followFar = followAge > 1.5 && held ? followFar + dt : 0;
                if (followFar > FollowGrabSec) { followOverride = true; followClearT = 0; }
            }
            Following = !followOverride;
            TakeOver = followOverride;      // fica pedido ate a IA/GPS parar (auto = 0)
            if (!Following) return;

            o.Follow = true;
            o.State = f.Auto == 2 ? "following GPS steering" : "following AI steering";
            o.SpringOffset = Clamp(followTgt, -1, 1);
            o.SpringK = 1.0;
            // 0.16: volantes de engrenagens a ~55% do pico (antes 2,5 Nm = 100% de um G29 durante toda a tarefa)
            o.SpringNm = Math.Min(s.MaxNm, s.GearDriven ? 0.55 * s.PeakNm : FollowNm);
            o.FrictionNm = 0;
            o.DamperNm = 0.25;
            o.DamperK = 0.12;
        }

        // (0.13: a normalizacao por volante, a centragem moldada e a conversao para unidades do
        // dispositivo passaram para Devices/DirectInput/DiConditionMapper.cs; a mistura final para
        // Ffb/FfbMixer.cs.)
    }
}
