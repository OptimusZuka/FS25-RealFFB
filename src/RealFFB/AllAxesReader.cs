// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.19: le TODOS os eixos absolutos que o Windows expoe para o volante, seja qual for o tipo.
//
// O formato principal (FfbDevice) pede os eixos por tipo: X, Y, Z, Rx, Ry, Rz e 2 sliders. Alguns volantes
// antigos (relato: Logitech MOMO Racing, issue #14) expoem os pedais de forma que esse formato nao apanha:
// o joy.cpl mostra-os a mexer, mas a app via-os sempre parados. Este leitor abre uma SEGUNDA ligacao ao mesmo
// volante, so de leitura (nao exclusiva, sem efeitos, sem alterar nenhuma propriedade), com um formato
// montado a partir da lista real de eixos. Nao toca no force feedback: se falhar, a app funciona como na 0.18.
//
// Seguranca:
// - Leitura falhada ou dados com mais de StaleMs = invalidos (os pedais ligados a estes eixos leem 0).
// - Eixo que o driver nao mapeou (intervalo ilegivel) = inutilizavel nesta sessao.
// - O intervalo original de cada eixo e lido (nada e alterado) e os valores sao convertidos para -10000..10000.
// - Nova tentativa de aquisicao no maximo a cada RetryMs; registos limitados.
// - Open/Read/Release sao chamados na thread dona do volante (a do FfbDevice), sob o lock dele; a info e o
//   snapshot sao objetos imutaveis trocados de uma vez (leituras consistentes de Count/Valores/Nomes).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FS25RealFFB
{
    internal sealed class AllAxesReader : IDisposable
    {
        public const int MaxAxes = 16;
        public const int StaleMs = 200, RetryMs = 500;
        private const int DIDFT_RELAXIS = 0x1, DIDFT_ABSAXIS = 0x2, DIDFT_AXIS = 0x3, DIDFT_OPTIONAL = unchecked((int)0x80000000);
        private const int DISCL_NONEXCLUSIVE = 0x2, DISCL_BACKGROUND = 0x8;
        // DIDEVICEOBJECTINSTANCEW (sem ponteiros: igual em x86 e x64)
        private const int OfsGuidType = 4, OfsType = 24, OfsName = 32, NameChars = 260, OfsCollection = 560, OfsUsagePage = 564, OfsUsage = 566, SizeWithUsage = 568;
        // DIOBJECTDATAFORMAT: const GUID* + 3 DWORD -> 16 bytes em x86, 24 em x64. DIDATAFORMAT: 24 / 32.
        private static readonly int OdfSize = IntPtr.Size == 8 ? 24 : 16;
        private static readonly int DfSize = IntPtr.Size == 8 ? 32 : 24;

        // Informacao fixa depois de abrir (imutavel)
        public sealed class Info
        {
            public string[] Names = new string[0];
            public string[] Keys = new string[0];
            public bool[] Duplicate = new bool[0];   // o formato principal ja le este eixo (mesmo tipo/instancia)
            public int[] DupOf = new int[0];         // indice do eixo padrao que le o mesmo objeto (-1 = nenhum)
            public bool[] Steering = new bool[0];    // e o eixo da direcao
            public bool[] Usable = new bool[0];      // mapeado e com intervalo valido
            public int Count { get { return Names.Length; } }
        }

        // Estado publicado de uma vez: metadados do dispositivo, valores, validade por eixo e hora (nunca misturados)
        private sealed class Snapshot
        {
            public Info Info;
            public int[] Values;
            public bool[] Valid;
            public int OkTick;
            public bool Ok;
        }

        private static readonly Info Empty = new Info();
        private volatile Info info = Empty;
        private volatile Snapshot snap;
        private IDirectInputDevice8W dev;
        private IntPtr state;
        private int[] rmin = new int[0], rmax = new int[0];
        private readonly List<IntPtr> allocs = new List<IntPtr>();
        private int nextRetryTick, failLogs;
        private Action<string> log = delegate { };

        public Info Axes { get { return info; } }
        public int Count { get { return info.Count; } }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumObjectsCallback(IntPtr lpddoi, IntPtr pvRef);

        private struct Obj { public Guid Type; public int DwType; public string Name; public int UsagePage, Usage, Collection; }

        // deviceId = "VVVV:PPPP" (entra na identidade dos eixos); stdTypes = dwType do objeto em cada offset do formato
        // principal (0 = desconhecido; todos 0 = usar a regra por tipo).
        public bool Open(IDirectInput8W di, Guid instance, IntPtr hwnd, Action<string> logger, string deviceId, int[] stdTypes)
        {
            Release();
            log = logger ?? delegate { };
            try
            {
                int hr = di.CreateDevice(ref instance, out dev, IntPtr.Zero);
                if (hr < 0 || dev == null) { log("[axes] second read-only connection refused " + DI.Hr(hr) + " (pedals use the standard axes only)"); dev = null; return false; }

                List<Obj> found = new List<Obj>();
                EnumObjectsCallback cb = delegate(IntPtr p, IntPtr r)
                {
                    try
                    {
                        int size = Marshal.ReadInt32(p, 0);
                        if (size < OfsName + NameChars * 2) return 1;   // estrutura desconhecida: ignorar
                        int t = Marshal.ReadInt32(p, OfsType);
                        if ((t & DIDFT_ABSAXIS) == 0 || (t & DIDFT_RELAXIS) != 0) return 1;   // so eixos absolutos
                        if (found.Count >= MaxAxes) return 0;
                        Obj o = new Obj();
                        byte[] g = new byte[16];
                        Marshal.Copy(new IntPtr(p.ToInt64() + OfsGuidType), g, 0, 16);
                        o.Type = new Guid(g);
                        o.DwType = t;
                        string nm = Marshal.PtrToStringUni(new IntPtr(p.ToInt64() + OfsName), NameChars) ?? "";
                        int z = nm.IndexOf('\0');
                        o.Name = (z >= 0 ? nm.Substring(0, z) : nm).Trim();
                        if (size >= SizeWithUsage)
                        {
                            o.Collection = (ushort)Marshal.ReadInt16(p, OfsCollection);
                            o.UsagePage = (ushort)Marshal.ReadInt16(p, OfsUsagePage);
                            o.Usage = (ushort)Marshal.ReadInt16(p, OfsUsage);
                        }
                        found.Add(o);
                    }
                    catch { }
                    return 1;   // DIENUM_CONTINUE
                };
                hr = dev.EnumObjects(Marshal.GetFunctionPointerForDelegate(cb), IntPtr.Zero, DIDFT_AXIS);
                GC.KeepAlive(cb);
                if (hr < 0 || found.Count == 0) { log("[axes] the wheel reports no absolute axes " + DI.Hr(hr)); Release(); return false; }

                int n = found.Count;
                IntPtr objects = Alloc(OdfSize * n);
                for (int i = 0; i < n; i++)
                {
                    int b = i * OdfSize;
                    Marshal.WriteIntPtr(objects, b, IntPtr.Zero);                                 // qualquer tipo
                    Marshal.WriteInt32(objects, b + IntPtr.Size, i * 4);                          // offset no estado
                    Marshal.WriteInt32(objects, b + IntPtr.Size + 4, (found[i].DwType & 0x00FFFF00) | DIDFT_ABSAXIS | DIDFT_OPTIONAL);   // esta instancia
                    Marshal.WriteInt32(objects, b + IntPtr.Size + 8, 0);
                }
                IntPtr format = Alloc(DfSize);
                Marshal.WriteInt32(format, 0, DfSize);
                Marshal.WriteInt32(format, 4, OdfSize);
                Marshal.WriteInt32(format, 8, 1);   // DIDF_ABSAXIS
                Marshal.WriteInt32(format, 12, 4 * n);
                Marshal.WriteInt32(format, 16, n);
                Marshal.WriteIntPtr(format, IntPtr.Size == 8 ? 24 : 20, objects);
                state = Alloc(4 * n);

                hr = dev.SetDataFormat(format);
                if (hr < 0) { log("[axes] SetDataFormat refused " + DI.Hr(hr)); Release(); return false; }
                hr = dev.SetCooperativeLevel(hwnd, DISCL_NONEXCLUSIVE | DISCL_BACKGROUND);
                if (hr < 0) { log("[axes] SetCooperativeLevel refused " + DI.Hr(hr)); Release(); return false; }

                // Intervalo: NAO se muda nada nesta ligacao (nem no driver). Le-se o intervalo original de cada eixo e a
                // app converte para -10000..10000. Eixo cujo intervalo nao se le = nao ficou mapeado: inutilizavel.
                Info inf = new Info();
                inf.Names = new string[n]; inf.Keys = new string[n]; inf.Usable = new bool[n];
                Guid[] types = new Guid[n];
                int[] dw = new int[n];
                for (int i = 0; i < n; i++) { types[i] = found[i].Type; dw[i] = found[i].DwType; }
                inf.DupOf = PedalMath.DuplicateOf(types, dw, stdTypes);
                inf.Duplicate = new bool[n]; inf.Steering = new bool[n];
                for (int i = 0; i < n; i++) { inf.Duplicate[i] = inf.DupOf[i] >= 0; inf.Steering[i] = inf.DupOf[i] == 0; }
                string devId = string.IsNullOrEmpty(deviceId) ? "?" : deviceId;
                int[] lo = new int[n], hi = new int[n];
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    inf.Usable[i] = GetRange(i * 4, out lo[i], out hi[i]) && (long)hi[i] - lo[i] >= 16;
                    inf.Names[i] = found[i].Name.Length > 0 ? found[i].Name : "Axis " + (i + 1);
                    inf.Keys[i] = devId + "|" + PedalMath.AxisKey(found[i].Type, (found[i].DwType >> 8) & 0xFFFF, found[i].UsagePage, found[i].Usage, found[i].Collection);
                    sb.Append(i == 0 ? "" : ", ").Append(inf.Names[i]);
                    if (found[i].UsagePage != 0) sb.Append(" (HID ").Append(found[i].UsagePage.ToString("X2")).Append(':').Append(found[i].Usage.ToString("X2")).Append(')');
                    if (inf.Steering[i]) sb.Append(" [steering]");
                    else if (inf.Duplicate[i]) sb.Append(" [standard]");
                    if (!inf.Usable[i]) sb.Append(" [unusable]");
                }
                rmin = lo; rmax = hi;
                hr = dev.Acquire();
                if (hr < 0) { log("[axes] Acquire refused " + DI.Hr(hr) + " (will retry)"); nextRetryTick = Environment.TickCount + RetryMs; }
                info = inf;
                log("[axes] all axes reported by Windows (" + n + "): " + sb);
                return true;
            }
            catch (Exception ex) { log("[axes] " + ex.Message); Release(); return false; }
        }

        // Le o estado. Falha = snapshot invalido ja (nunca fica o ultimo valor).
        public void Read()
        {
            IDirectInputDevice8W d = dev;
            Info inf = info;
            if (d == null || inf.Count == 0 || state == IntPtr.Zero) return;
            int now = Environment.TickCount;
            int n = inf.Count;
            bool ok = false;
            int[] vals = new int[n];
            bool[] valid = new bool[n];
            try
            {
                int hr = d.Poll();
                if (hr >= 0) hr = d.GetDeviceState(4 * n, state);
                if (hr >= 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        int v = 0;
                        valid[i] = inf.Usable[i] && PedalMath.Scale(Marshal.ReadInt32(state, i * 4), rmin[i], rmax[i], out v);
                        vals[i] = valid[i] ? v : 0;   // conversao falhada = invalido, nunca um 0 valido
                    }
                    ok = true;
                    failLogs = 0;
                }
                else
                {
                    if (failLogs < 3) { failLogs++; log("[axes] read failed " + DI.Hr(hr) + " (pedals on these axes read 0)"); }
                    if (now - nextRetryTick >= 0) { nextRetryTick = now + RetryMs; d.Acquire(); }
                }
            }
            catch { ok = false; }
            Snapshot prev = snap;
            Snapshot s = new Snapshot();
            s.Info = inf; s.Values = vals; s.Valid = valid; s.Ok = ok;
            s.OkTick = ok ? now : (prev != null ? prev.OkTick : now - StaleMs - 1);
            snap = s;
        }

        // Valor de um eixo da lista completa. false = indisponivel (falha de leitura, dados velhos, eixo inutilizavel).
        public bool TryGet(int k, out int value)
        {
            value = 0;
            Info inf = info;
            Snapshot s = snap;
            if (s == null || !s.Ok || s.Info != inf || k < 0 || k >= inf.Count || k >= s.Values.Length || !s.Valid[k]) return false;
            if (Environment.TickCount - s.OkTick > StaleMs) return false;
            value = s.Values[k];
            return true;
        }

        private bool GetRange(int offset, out int min, out int max)
        {
            min = max = 0;
            IntPtr p = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.WriteInt32(p, 0, 24); Marshal.WriteInt32(p, 4, 16);
                Marshal.WriteInt32(p, 8, offset); Marshal.WriteInt32(p, 12, DI.DIPH_BYOFFSET);
                if (dev.GetProperty(new IntPtr(DI.DIPROP_RANGE), p) < 0) return false;
                min = Marshal.ReadInt32(p, 16); max = Marshal.ReadInt32(p, 20);
                return true;
            }
            catch { return false; }
            finally { Marshal.FreeHGlobal(p); }
        }

        private IntPtr Alloc(int bytes)
        {
            IntPtr p = Marshal.AllocHGlobal(bytes);
            for (int i = 0; i < bytes; i++) Marshal.WriteByte(p, i, 0);
            allocs.Add(p);
            return p;
        }

        // Idempotente. A info e o snapshot ficam vazios ANTES de libertar a memoria.
        public void Release()
        {
            info = Empty;
            snap = null;
            state = IntPtr.Zero;
            IDirectInputDevice8W d = dev;
            dev = null;
            if (d != null)
            {
                try { d.Unacquire(); } catch { }
                try { Marshal.ReleaseComObject(d); } catch { }
            }
            foreach (IntPtr p in allocs) { try { Marshal.FreeHGlobal(p); } catch { } }
            allocs.Clear();
            rmin = new int[0]; rmax = new int[0];
            failLogs = 0;
        }

        public void Dispose() { Release(); }
    }
}
