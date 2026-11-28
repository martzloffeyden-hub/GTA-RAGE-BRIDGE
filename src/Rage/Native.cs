// Rage Bridge V - NativeFunction: RPH's dynamic native caller (NativeFunction.Natives.SET_PED_X(ped, 1)),
// CallByName/CallByHash, mapped onto SHVDN3 Function.Call with GTA.Native.Hash names, by-ref out arguments and
// generic return types (Natives.GET_X<bool>(...)) resolved from the C# runtime binder.
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using GTA.Native;
using RageBridge;

namespace Rage.Native
{
    public sealed class NativeArgument
    {
        internal readonly object Value;
        public NativeArgument(object value) { Value = value; }
        public static implicit operator NativeArgument(bool v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(byte v) { return new NativeArgument((int)v); }
        public static implicit operator NativeArgument(short v) { return new NativeArgument((int)v); }
        public static implicit operator NativeArgument(int v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(uint v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(long v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(ulong v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(float v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(double v) { return new NativeArgument((float)v); }
        public static implicit operator NativeArgument(string v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(IntPtr v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(Vector3 v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(Model v) { return new NativeArgument(v.Hash); }
        public static implicit operator NativeArgument(Entity v) { return new NativeArgument(v); }
        public static implicit operator NativeArgument(Blip v) { return new NativeArgument(v); }
        // RPH declares op_Implicit(IHandleable); C# forbids interface conversions, but plugins only bind the
        // method by name and signature, so a plain static method with that name satisfies their IL.
        public static NativeArgument op_Implicit(IHandleable v) { return new NativeArgument(v); }
    }

    public sealed unsafe class NativeString : IDisposable
    {
        IntPtr mem;
        public NativeString(string s) { mem = Marshal.StringToHGlobalAnsi(s ?? ""); }
        public sbyte* Value { get { return (sbyte*)mem.ToPointer(); } }
        public IntPtr Pointer { get { return mem; } }
        public override string ToString() { return Marshal.PtrToStringAnsi(mem); }
        public void Dispose() { if (mem != IntPtr.Zero) { Marshal.FreeHGlobal(mem); mem = IntPtr.Zero; } }
    }

    public static class NativeFunction
    {
        static readonly DynamicNatives natives = new DynamicNatives();
        public static dynamic Natives { get { return natives; } }

        public static T CallByName<T>(string name, params NativeArgument[] args) { return (T)NativeBridge.Invoke(NativeBridge.Resolve(name), Unwrap(args), typeof(T)); }
        public static T CallByHash<T>(ulong hash, params NativeArgument[] args) { return (T)NativeBridge.Invoke(hash, Unwrap(args), typeof(T)); }
        public static void CallByName(string name, params NativeArgument[] args) { NativeBridge.Invoke(NativeBridge.Resolve(name), Unwrap(args), typeof(void)); }
        public static void CallByHash(ulong hash, params NativeArgument[] args) { NativeBridge.Invoke(hash, Unwrap(args), typeof(void)); }
        // Raw native addresses are an RPH-internal feature with no SHVDN equivalent.
        public static T CallByAddress<T>(IntPtr address, params NativeArgument[] args) { NativeBridge.Unsupported("NativeFunction.CallByAddress"); return default(T); }
        static object[] Unwrap(NativeArgument[] args)
        {
            if (args == null) return new object[0];
            var o = new object[args.Length];
            for (int i = 0; i < args.Length; i++) o[i] = args[i] == null ? null : args[i].Value;
            return o;
        }
    }

    sealed class DynamicNatives : DynamicObject
    {
        public override bool TryInvokeMember(InvokeMemberBinder binder, object[] args, out object result)
        {
            NativeBridge.Site site = NativeBridge.SiteFor(binder);
            if (site.ByRef == null) { result = NativeBridge.Invoke(site.Hash, args, site.Return); return true; }
            result = NativeBridge.InvokeByRef(site, args);
            return true;
        }
        public override bool TryGetMember(GetMemberBinder binder, out object result) { result = null; return true; }
    }

    // Untyped native return: RPH lets plugins write `bool b = Natives.IS_X(...)` or `if (Natives.IS_X(...))`.
    public sealed class NativeReturn : DynamicObject
    {
        readonly ulong raw;
        internal NativeReturn(ulong raw) { this.raw = raw; }
        internal ulong Raw { get { return raw; } }
        public override bool TryConvert(ConvertBinder binder, out object result)
        {
            result = NativeBridge.FromRaw(raw, binder.Type);
            return true;
        }
        public override bool TryUnaryOperation(UnaryOperationBinder binder, out object result)
        {
            bool b = (uint)raw != 0;
            switch (binder.Operation)
            {
                case ExpressionType.IsTrue: result = b; return true;
                case ExpressionType.IsFalse: result = !b; return true;
                case ExpressionType.Not: result = !b; return true;
            }
            result = null; return false;
        }
        public override bool TryBinaryOperation(BinaryOperationBinder binder, object arg, out object result)
        {
            if (arg is NativeReturn) arg = (long)((NativeReturn)arg).raw;
            if (arg is Enum) arg = Convert.ToInt64(arg);
            if (!(arg == null || arg is IConvertible)) { result = null; return false; }
            long a = (long)raw, o = arg == null ? 0 : Convert.ToInt64(arg, CultureInfo.InvariantCulture);
            switch (binder.Operation)
            {
                case ExpressionType.Equal: result = (int)a == (int)o; return true;
                case ExpressionType.NotEqual: result = (int)a != (int)o; return true;
            }
            result = null; return false;
        }
        public override string ToString() { return ((int)raw).ToString(); }
    }
}

namespace RageBridge
{
    using Rage;
    using Rage.Native;

    public static class NativeBridge
    {
        static readonly Dictionary<string, ulong> names = new Dictionary<string, ulong>(StringComparer.Ordinal);
        static readonly HashSet<string> warned = new HashSet<string>();
        public static int Calls, Unknown;

        public static ulong Resolve(string name)
        {
            ulong h;
            lock (names) if (names.TryGetValue(name, out h)) return h;
            h = ParseName(name);
            if (h == 0)
            {
                lock (warned) if (warned.Add(name)) { Unknown++; Log.Write("Unknown native name '" + name + "' (call ignored)"); }
            }
            lock (names) names[name] = h;
            return h;
        }

        // Accepts SHVDN names, RPH-style hashes ("x5A5F40FE637EB584", "_0x5A5F...", "0x...") and old "_NAME" forms.
        public static ulong ParseName(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            string n = name;
            if (n.StartsWith("_0x", StringComparison.OrdinalIgnoreCase)) n = n.Substring(3);
            else if (n.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) n = n.Substring(2);
            else if (n.Length > 8 && (n[0] == 'x' || n[0] == 'X') && IsHex(n.Substring(1))) n = n.Substring(1);
            ulong v;
            if (n != name && ulong.TryParse(n, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return v;
            Hash e;
            if (Enum.TryParse(name, false, out e) && Enum.IsDefined(typeof(Hash), e)) return (ulong)e;
            if (name.StartsWith("_") && Enum.TryParse(name.TrimStart('_'), false, out e) && Enum.IsDefined(typeof(Hash), e)) return (ulong)e;
            return 0;
        }
        static bool IsHex(string s)
        {
            foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
            return s.Length > 0;
        }

        public sealed class Site { public ulong Hash; public Type Return; public bool[] ByRef; }
        static readonly Dictionary<object, Site> sites = new Dictionary<object, Site>();

        internal static Site SiteFor(InvokeMemberBinder binder)
        {
            Site s;
            lock (sites) if (sites.TryGetValue(binder, out s)) return s;
            s = new Site { Hash = Resolve(binder.Name), Return = null };
            IList<Type> ta = BinderProperty<IList<Type>>(binder, "TypeArguments");
            if (ta != null && ta.Count == 1) s.Return = ta[0];
            var infos = BinderProperty<System.Collections.IEnumerable>(binder, "ArgumentInfo");
            if (infos != null)
            {
                var flags = new List<bool>();
                bool any = false, first = true;
                foreach (object info in infos)
                {
                    if (first) { first = false; continue; } // receiver (NativeFunction.Natives itself)
                    int f = Convert.ToInt32(InfoFlags(info));
                    bool byRef = (f & (8 | 16)) != 0; // CSharpArgumentInfoFlags.IsRef | IsOut
                    flags.Add(byRef); any |= byRef;
                }
                if (any) s.ByRef = flags.ToArray();
            }
            lock (sites) sites[binder] = s;
            return s;
        }

        static T BinderProperty<T>(object binder, string prop) where T : class
        {
            for (Type t = binder.GetType(); t != null; t = t.BaseType)
            {
                foreach (Type itf in t.GetInterfaces())
                {
                    PropertyInfo p = itf.GetProperty(prop, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (p != null) return p.GetValue(binder, null) as T;
                }
                PropertyInfo q = t.GetProperty(prop, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (q != null) return q.GetValue(binder, null) as T;
            }
            return null;
        }
        static object InfoFlags(object info)
        {
            Type t = info.GetType();
            PropertyInfo p = t.GetProperty("Flags", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (p != null) return p.GetValue(info, null);
            FieldInfo f = t.GetField("_flags", BindingFlags.NonPublic | BindingFlags.Instance) ?? t.GetField("m_flags", BindingFlags.NonPublic | BindingFlags.Instance);
            return f != null ? f.GetValue(info) : 0;
        }

        static void AddInput(List<InputArgument> list, object v)
        {
            if (v == null) { list.Add(0); return; }
            if (v is NativeArgument) { AddInput(list, ((NativeArgument)v).Value); return; }
            if (v is InputArgument) { list.Add((InputArgument)v); return; }
            if (v is bool) { list.Add((bool)v); return; }
            if (v is int) { list.Add((int)v); return; }
            if (v is uint) { list.Add((uint)v); return; }
            if (v is float) { list.Add((float)v); return; }
            if (v is double) { list.Add((float)(double)v); return; }
            if (v is long) { list.Add((long)v); return; }
            if (v is ulong) { list.Add((ulong)v); return; }
            if (v is short || v is ushort || v is byte || v is sbyte) { list.Add(Convert.ToInt32(v)); return; }
            if (v is string) { list.Add((string)v); return; }
            if (v is IntPtr) { list.Add(((IntPtr)v).ToInt64()); return; }
            if (v is Rage.Vector3) { var x = (Rage.Vector3)v; list.Add(x.X); list.Add(x.Y); list.Add(x.Z); return; }
            if (v is Rage.Model) { list.Add(((Rage.Model)v).Hash); return; }
            if (v is PoolHandle) { list.Add((int)((PoolHandle)v).Value); return; }
            if (v is IHandleable) { list.Add((int)((IHandleable)v).Handle.Value); return; }
            if (v is NativeString) { list.Add(((NativeString)v).Pointer.ToInt64()); return; }
            if (v is Enum) { long e = Convert.ToInt64(v); if (e >= int.MinValue && e <= uint.MaxValue) list.Add((int)e); else list.Add(e); return; }
            if (v is NativeReturn) { list.Add((int)((NativeReturn)v).Raw); return; }
            list.Add(Convert.ToInt32(v, CultureInfo.InvariantCulture));
        }

        public static void Unsupported(string what)
        {
            lock (warned) if (warned.Add(what)) Log.Write(what + " is not supported by Rage Bridge (call ignored)");
        }

        // Natives are only legal on SHVDN script threads (host + fiber hosts); a plugin's own Thread gets an
        // exception it can catch instead of corrupting the game.
        internal static void RequireScriptThread()
        {
            if (!Fibers.OnScriptThread) throw new InvalidOperationException("Native called outside a GameFiber (plugin background thread).");
        }

        public static object Invoke(ulong hash, object[] args, Type ret)
        {
            RequireScriptThread();
            Calls++;
            if (hash == 0) return ret == null || ret == typeof(void) ? null : Default(ret);
            var list = new List<InputArgument>();
            foreach (object a in args) AddInput(list, a);
            InputArgument[] a2 = list.ToArray();
            Hash h = (Hash)hash;
            if (ret == typeof(void)) { Function.Call(h, a2); return null; }
            if (ret == null) return new NativeReturn(Function.Call<ulong>(h, a2));
            return CallTyped(h, a2, ret);
        }

        internal static object InvokeByRef(Site site, object[] args)
        {
            RequireScriptThread();
            Calls++;
            var list = new List<InputArgument>();
            var outs = new Dictionary<int, OutputArgument>();
            for (int i = 0; i < args.Length; i++)
            {
                if (i < site.ByRef.Length && site.ByRef[i])
                {
                    var o = args[i] is Rage.Vector3 || args[i] == null ? new OutputArgument() : new OutputArgument(PlainValue(args[i]));
                    outs[i] = o; list.Add(o);
                }
                else AddInput(list, args[i]);
            }
            if (site.Hash == 0) return site.Return == null ? null : Default(site.Return);
            Hash h = (Hash)site.Hash;
            object result;
            if (site.Return == null) result = new NativeReturn(Function.Call<ulong>(h, list.ToArray()));
            else if (site.Return == typeof(void)) { Function.Call(h, list.ToArray()); result = null; }
            else result = CallTyped(h, list.ToArray(), site.Return);
            foreach (var kv in outs)
            {
                Type t = args[kv.Key] == null ? typeof(int) : args[kv.Key].GetType();
                args[kv.Key] = ReadOutput(kv.Value, t);
            }
            return result;
        }

        static object PlainValue(object v)
        {
            if (v is IHandleable) return (int)((IHandleable)v).Handle.Value;
            if (v is Enum) return Convert.ToInt32(v);
            if (v is double) return (float)(double)v;
            return v;
        }

        static object ReadOutput(OutputArgument o, Type t)
        {
            if (t == typeof(float)) return o.GetResult<float>();
            if (t == typeof(bool)) return o.GetResult<bool>();
            if (t == typeof(uint)) return o.GetResult<uint>();
            if (t == typeof(long)) return o.GetResult<long>();
            if (t == typeof(ulong)) return o.GetResult<ulong>();
            if (t == typeof(double)) return (double)o.GetResult<float>();
            if (t == typeof(Rage.Vector3)) return Nat.R(o.GetResult<GTA.Math.Vector3>());
            if (t == typeof(string)) return o.GetResult<string>();
            if (typeof(Entity).IsAssignableFrom(t)) return Entities.From(o.GetResult<int>());
            if (t == typeof(Blip)) { int b = o.GetResult<int>(); return b == 0 ? null : Blip.FromHandle(b); }
            if (t == typeof(Rage.Model)) return new Rage.Model(o.GetResult<uint>());
            if (t == typeof(PoolHandle)) return new PoolHandle(o.GetResult<uint>());
            if (t.IsEnum) return Enum.ToObject(t, o.GetResult<int>());
            // an unassigned reference-type out argument arrives as null (type unknown): hand back the raw int
            if (!typeof(IConvertible).IsAssignableFrom(t)) return o.GetResult<int>();
            return Convert.ChangeType(o.GetResult<int>(), t, CultureInfo.InvariantCulture);
        }

        static object CallTyped(Hash h, InputArgument[] a, Type t)
        {
            if (t == typeof(bool)) return Function.Call<bool>(h, a);
            if (t == typeof(int)) return Function.Call<int>(h, a);
            if (t == typeof(uint)) return Function.Call<uint>(h, a);
            if (t == typeof(float)) return Function.Call<float>(h, a);
            if (t == typeof(double)) return (double)Function.Call<float>(h, a);
            if (t == typeof(long)) return Function.Call<long>(h, a);
            if (t == typeof(ulong)) return Function.Call<ulong>(h, a);
            if (t == typeof(short)) return (short)Function.Call<int>(h, a);
            if (t == typeof(byte)) return (byte)Function.Call<int>(h, a);
            if (t == typeof(string)) return Function.Call<string>(h, a);
            if (t == typeof(IntPtr)) return new IntPtr(Function.Call<long>(h, a));
            if (t == typeof(Rage.Vector3)) return Nat.R(Function.Call<GTA.Math.Vector3>(h, a));
            if (t == typeof(Rage.Model)) return new Rage.Model(Function.Call<uint>(h, a));
            if (t == typeof(Blip)) { int b = Function.Call<int>(h, a); return b == 0 ? null : Blip.FromHandle(b); }
            if (typeof(Entity).IsAssignableFrom(t)) { int e = Function.Call<int>(h, a); return e == 0 ? null : Entities.From(e); }
            if (t == typeof(PoolHandle)) return new PoolHandle(Function.Call<uint>(h, a));
            if (t.IsEnum)
            {
                Type u = Enum.GetUnderlyingType(t);
                return Enum.ToObject(t, u == typeof(long) || u == typeof(ulong) ? (object)Function.Call<long>(h, a) : Function.Call<int>(h, a));
            }
            if (t == typeof(object)) return new NativeReturn(Function.Call<ulong>(h, a));
            return FromRaw(Function.Call<ulong>(h, a), t);
        }

        public static object FromRaw(ulong raw, Type t)
        {
            if (t == typeof(bool)) return (uint)raw != 0;
            if (t == typeof(int)) return (int)raw;
            if (t == typeof(uint)) return (uint)raw;
            if (t == typeof(long)) return (long)raw;
            if (t == typeof(ulong)) return raw;
            if (t == typeof(short)) return (short)raw;
            if (t == typeof(byte)) return (byte)raw;
            if (t == typeof(float)) return BitConverter.ToSingle(BitConverter.GetBytes((uint)raw), 0);
            if (t == typeof(double)) return (double)BitConverter.ToSingle(BitConverter.GetBytes((uint)raw), 0);
            if (t == typeof(IntPtr)) return new IntPtr((long)raw);
            if (t == typeof(string)) return raw == 0 ? null : Marshal.PtrToStringAnsi(new IntPtr((long)raw));
            if (t == typeof(Rage.Model)) return new Rage.Model((uint)raw);
            if (typeof(Entity).IsAssignableFrom(t)) return Entities.From((int)raw);
            if (t == typeof(Blip)) return (int)raw == 0 ? null : Blip.FromHandle((int)raw);
            if (t.IsEnum) return Enum.ToObject(t, (long)raw);
            if (t == typeof(object)) return new NativeReturn(raw);
            return Default(t);
        }

        static object Default(Type t) { return t.IsValueType ? Activator.CreateInstance(t) : null; }
    }
}
