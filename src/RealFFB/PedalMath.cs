// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.19: contas dos pedais e escolha de eixos, sem hardware (testadas em tests/Ffb).
using System;

namespace FS25RealFFB
{
    internal static class PedalMath
    {
        public const double DeadZone = 0.04;          // pedal solto = 0 (senao o FS25 trava/faz re)
        public const int DetectMinDelta = 2000;       // movimento minimo no Detetar (escala -10000..10000)
        public static readonly double[] BrakeCurves = { 0.7, 1.0, 1.6, 2.2 };   // sensivel, linear, progressiva, muito progressiva

        // Expoente do travao seguro: valores corrompidos (NaN, infinito, fora do intervalo) voltam ao linear / ao limite.
        public static double SafeCurve(double c)
        {
            if (double.IsNaN(c) || double.IsInfinity(c)) return 1.0;
            return Math.Max(0.5, Math.Min(3.0, c));
        }

        // Valor do pedal 0..1. Leitura invalida, calibracao vazia ou qualquer conta invalida = 0 (pedal solto),
        // nunca "meio pedal". Linear (curva 1) e exatamente a conta da 0.18.
        public static double Normalize(bool valid, int value, int rel, int full, bool invert, double curve)
        {
            if (!valid) return 0;
            if (invert) { int t = rel; rel = full; full = t; }
            if (full == rel) return 0;
            double x = (value - (double)rel) / ((double)full - rel);
            x = (x - DeadZone) / (1 - DeadZone);
            if (double.IsNaN(x) || x <= 0) return 0;
            if (x > 1) x = 1;
            curve = SafeCurve(curve);
            if (Math.Abs(curve - 1.0) > 1e-9) x = Math.Pow(x, curve);
            return (double.IsNaN(x) || double.IsInfinity(x)) ? 0 : Math.Max(0, Math.Min(1, x));
        }

        // Indice da curva mais proxima do valor guardado (para a lista da interface).
        public static int CurveIndex(double c)
        {
            c = SafeCurve(c);
            int sel = 1;
            for (int i = 0; i < BrakeCurves.Length; i++) if (Math.Abs(BrakeCurves[i] - c) < Math.Abs(BrakeCurves[sel] - c)) sel = i;
            return sel;
        }

        // "Pedais desligados da base": a protecao da 0.18 (todos os eixos padrao 1..7 exatamente a 0) mantem-se.
        // Os eixos extra so contam se estiverem atribuidos a um pedal: um eixo extra que duplica a direcao (ou
        // outro eixo qualquer) nunca desliga a protecao.
        public static bool PedalsDead(int[] standard, int[] mappedExtraValues)
        {
            for (int k = 1; k < standard.Length; k++) if (standard[k] != 0) return false;
            if (mappedExtraValues != null) foreach (int v in mappedExtraValues) if (v != 0) return false;
            return true;
        }

        // Escolha do eixo no Detetar. Primeiro os eixos padrao (1..standardCount-1), exatamente como na 0.18; so se
        // nenhum padrao mexer o suficiente se olha para os extra elegiveis (validos, nao direcao, nao duplicados de
        // um padrao, nao usados por outro pedal). Devolve -1 se nada mexeu.
        public static int ChooseAxis(int[] delta, int standardCount, bool[] eligible)
        {
            int best = -1, bestD = 0;
            for (int k = 1; k < standardCount && k < delta.Length; k++)
                if (eligible[k] && delta[k] > bestD) { bestD = delta[k]; best = k; }
            if (best >= 0 && bestD >= DetectMinDelta) return best;
            best = -1; bestD = 0;
            for (int k = standardCount; k < delta.Length; k++)
                if (eligible[k] && delta[k] > bestD) { bestD = delta[k]; best = k; }
            return (best >= 0 && bestD >= DetectMinDelta) ? best : -1;
        }

        // Eixos da lista completa que o formato principal ja le (mesmo tipo, pela ordem das instancias) e o da direcao.
        // O formato principal pede, por tipo e "qualquer instancia": X, Y, Z, Rx, Ry, Rz, Slider, Slider.
        public static readonly Guid[] StandardTypes = {
            new Guid("A36D02E0-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02E1-C9F3-11CF-BFC7-444553540000"),
            new Guid("A36D02E2-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02F4-C9F3-11CF-BFC7-444553540000"),
            new Guid("A36D02F5-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02E3-C9F3-11CF-BFC7-444553540000"),
            new Guid("A36D02E4-C9F3-11CF-BFC7-444553540000"), new Guid("A36D02E4-C9F3-11CF-BFC7-444553540000") };

        public static void MarkDuplicates(Guid[] types, out bool[] dup, out bool[] steer)
        {
            dup = new bool[types.Length];
            steer = new bool[types.Length];
            bool[] slotUsed = new bool[StandardTypes.Length];
            for (int i = 0; i < types.Length; i++)
            {
                for (int s = 0; s < StandardTypes.Length; s++)
                {
                    if (slotUsed[s] || types[i] != StandardTypes[s]) continue;
                    slotUsed[s] = true; dup[i] = true;
                    if (s == 0) steer[i] = true;
                    break;
                }
            }
        }

        // Identidade de um eixo extra para as definicoes: tipo, numero de instancia e uso HID. Um pedal so volta a
        // ligar-se se houver exatamente um eixo com a mesma identidade; senao fica desligado (nunca noutro eixo).
        public static string AxisKey(Guid type, int instance, int usagePage, int usage, int collection)
        {
            return type.ToString("N") + ":" + instance + ":" + usagePage.ToString("X") + ":" + usage.ToString("X") + ":" + collection;
        }

        public static int ResolveKey(string key, string[] keys)
        {
            if (string.IsNullOrEmpty(key) || keys == null) return -1;
            int found = -1;
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i] != key) continue;
                if (found >= 0) return -1;   // ambiguo: nao adivinhar
                found = i;
            }
            return found;
        }

        // Valor na escala -10000..10000 a partir do intervalo real do eixo (o driver pode recusar o intervalo pedido).
        public static bool Scale(int raw, int min, int max, out int scaled)
        {
            scaled = 0;
            if ((long)max - min < 16) return false;   // intervalo invalido ou pequeno demais
            double t = (raw - (double)min) / ((double)max - min);
            if (double.IsNaN(t)) return false;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            scaled = (int)Math.Round(-10000 + 20000 * t);
            return true;
        }
    }
}
