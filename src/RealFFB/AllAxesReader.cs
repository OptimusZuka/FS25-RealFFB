// FS25 RealFFB - Copyright (c) 2026 OptimusZuka. All rights reserved. See LICENSE.
// 0.19: le TODOS os eixos que o Windows expoe para o volante, seja qual for o tipo.
//
// O formato principal (FfbDevice) pede os eixos por tipo: X, Y, Z, Rx, Ry, Rz e 2 sliders. Alguns volantes
// antigos (relato: Logitech MOMO Racing, issue #14) expoem os pedais como eixos que nao encaixam nesses tipos:
// o joy.cpl mostra-os a mexer, mas a app via-os sempre parados. Este leitor abre uma SEGUNDA ligacao ao mesmo
// volante, so de leitura (nao exclusiva, sem efeitos), com um formato montado a partir da lista real de eixos.
// Nao toca no force feedback: se falhar, a app funciona exatamente como antes.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FS25RealFFB
{
    internal sealed class AllAxesReader : IDisposable
    {
        public const int MaxAxes = 16;
        private const int DIDFT_AXIS = 0x3, DIDFT_OPTIONAL = unchecked((int)0x80000000);
        private const int DISCL_NONEXCLUSIVE = 0x2, DISCL_BACKGROUND = 0x8;

        private IDirectInputDevice8W dev;
        private IntPtr format, objects, state;
        private readonly List<IntPtr> allocs = new List<IntPtr>();
        private int[] values = new int[0];
        private string[] names = new string[0];

        public int Count { get { return values.Length; } }
        public int[] Values { get { return values; } }
        public string[] Names { get { return names; } }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EnumObjectsCallback(IntPtr lpddoi, IntPtr pvRef);

        private struct Obj { public int Type; public string Name; public int UsagePage, Usage; }

        // DIDEVICEOBJECTINSTANCEW: dwSize 0, guidType 4, dwOfs 20, dwType 24, dwFlags 28, tszName 32 (260 WCHAR),
        // dwFFMaxForce 552, dwFFForceResolution 556, wCollectionNumber 560, wDesignatorIndex 562, wUsagePage 564, wUsage 566
        public bool Open(IDirectInput8W di, Guid instance, IntPtr hwnd, Action<string> log)
        {
            try
            {
                int hr = di.CreateDevice(ref instance, out dev, IntPtr.Zero);
                if (hr < 0 || dev == null) { log("[axes] second read-only connection refused " + DI.Hr(hr)); dev = null; return false; }

                List<Obj> found = new List<Obj>();
                EnumObjectsCallback cb = delegate(IntPtr p, IntPtr r)
                {
                    if (found.Count >= MaxAxes) return 0;
                    Obj o = new Obj();
                    o.Type = Marshal.ReadInt32(p, 24);
                    o.Name = Marshal.PtrToStringUni(new IntPtr(p.ToInt64() + 32)) ?? "";
                    int size = Marshal.ReadInt32(p, 0);
                    if (size >= 568) { o.UsagePage = (ushort)Marshal.ReadInt16(p, 564); o.Usage = (ushort)Marshal.ReadInt16(p, 566); }
                    found.Add(o);
                    return 1;   // DIENUM_CONTINUE
                };
                hr = dev.EnumObjects(Marshal.GetFunctionPointerForDelegate(cb), IntPtr.Zero, DIDFT_AXIS);
                GC.KeepAlive(cb);
                if (hr < 0 || found.Count == 0) { log("[axes] the wheel reports no axes " + DI.Hr(hr)); Release(); return false; }

                int n = found.Count;
                objects = Alloc(24 * n);
                for (int i = 0; i < n; i++)
                {
                    Marshal.WriteIntPtr(objects, i * 24, IntPtr.Zero);                          // qualquer tipo
                    Marshal.WriteInt32(objects, i * 24 + 8, i * 4);                             // offset no estado
                    Marshal.WriteInt32(objects, i * 24 + 12, (found[i].Type & 0x00FFFF03) | DIDFT_OPTIONAL);   // esta instancia exata
                    Marshal.WriteInt32(objects, i * 24 + 16, 0);
                }
                format = Alloc(32);
                Marshal.WriteInt32(format, 0, 32);
                Marshal.WriteInt32(format, 4, 24);
                Marshal.WriteInt32(format, 8, 1);   // DIDF_ABSAXIS
                Marshal.WriteInt32(format, 12, 4 * n);
                Marshal.WriteInt32(format, 16, n);
                Marshal.WriteIntPtr(format, 24, objects);
                state = Alloc(4 * n);

                hr = dev.SetDataFormat(format);
                if (hr < 0) { log("[axes] SetDataFormat refused " + DI.Hr(hr)); Release(); return false; }
                hr = dev.SetCooperativeLevel(hwnd, DISCL_NONEXCLUSIVE | DISCL_BACKGROUND);
                if (hr < 0) { log("[axes] SetCooperativeLevel refused " + DI.Hr(hr)); Release(); return false; }
                SetRange(-10000, 10000);
                hr = dev.Acquire();
                if (hr < 0) { log("[axes] Acquire refused " + DI.Hr(hr)); Release(); return false; }

                values = new int[n];
                names = new string[n];
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    names[i] = found[i].Name.Length > 0 ? found[i].Name : "Axis " + (i + 1);
                    sb.Append(i == 0 ? "" : ", ").Append(names[i]);
                    if (found[i].UsagePage != 0) sb.Append(" (HID ").Append(found[i].UsagePage.ToString("X2")).Append(':').Append(found[i].Usage.ToString("X2")).Append(')');
                }
                log("[axes] all axes reported by Windows (" + n + "): " + sb);
                return true;
            }
            catch (Exception ex) { log("[axes] " + ex.Message); Release(); return false; }
        }

        public void Read()
        {
            if (dev == null) return;
            try
            {
                dev.Poll();
                if (dev.GetDeviceState(4 * values.Length, state) < 0) { dev.Acquire(); return; }
                for (int i = 0; i < values.Length; i++) values[i] = Marshal.ReadInt32(state, i * 4);
            }
            catch { }
        }

        private void SetRange(int min, int max)
        {
            IntPtr p = Marshal.AllocHGlobal(24);
            try
            {
                Marshal.WriteInt32(p, 0, 24); Marshal.WriteInt32(p, 4, 16);
                Marshal.WriteInt32(p, 8, 0); Marshal.WriteInt32(p, 12, DI.DIPH_DEVICE);
                Marshal.WriteInt32(p, 16, min); Marshal.WriteInt32(p, 20, max);
                dev.SetProperty(new IntPtr(DI.DIPROP_RANGE), p);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        private IntPtr Alloc(int bytes)
        {
            IntPtr p = Marshal.AllocHGlobal(bytes);
            for (int i = 0; i < bytes; i++) Marshal.WriteByte(p, i, 0);
            allocs.Add(p);
            return p;
        }

        public void Release()
        {
            try { if (dev != null) { dev.Unacquire(); Marshal.ReleaseComObject(dev); } } catch { }
            dev = null;
            foreach (IntPtr p in allocs) Marshal.FreeHGlobal(p);
            allocs.Clear();
            format = objects = state = IntPtr.Zero;
            values = new int[0];
            names = new string[0];
        }

        public void Dispose() { Release(); }
    }
}
