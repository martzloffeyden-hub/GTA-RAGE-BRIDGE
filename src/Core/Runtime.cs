// Shared runtime for the bridge: native call helpers, logging, randomness, paths and per-frame input state.
// SHVDN runs every script on its own thread but only one at a time, so plain statics are safe; locks guard the
// few things a plugin's own System.Threading threads could touch (log, random).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using GTA.Native;

namespace RageBridge
{
    public static class Rng
    {
        static readonly Random R = new Random();
        public static double NextDouble() { lock (R) return R.NextDouble(); }
        public static int Next(int max) { lock (R) return R.Next(max); }
        public static int Next(int min, int max) { lock (R) return R.Next(min, max); }
        public static bool Chance(double p) { return NextDouble() < p; }
        public static T Pick<T>(IList<T> list) { return list.Count == 0 ? default(T) : list[Next(list.Count)]; }
    }

    public static class Paths
    {
        static string root;
        // The game folder (where GTA5.exe lives); plugins open files relative to it.
        public static string Game
        {
            get
            {
                if (root == null)
                {
                    try { root = Path.GetDirectoryName(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName); }
                    catch { root = AppDomain.CurrentDomain.BaseDirectory; }
                }
                return root;
            }
        }
        // Offline tools (BindCheck) point the bridge at the real game folder.
        public static void SetGame(string dir) { root = dir; }
        public static string Resolve(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            return Path.IsPathRooted(path) ? path : Path.Combine(Game, path);
        }
        public static string Plugins { get { return Path.Combine(Game, "plugins"); } }
        public static string LspdfrPlugins { get { return Path.Combine(Plugins, "LSPDFR"); } }
        public static string LspdfrData { get { return Path.Combine(Game, "lspdfr"); } }
        public static string BridgeDir { get { return Path.Combine(Path.Combine(Game, "scripts"), "RageBridge"); } }
    }

    public static class Log
    {
        static readonly object Gate = new object();
        static string file;
        public static readonly List<string> Recent = new List<string>();

        public static void Write(string text)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + text;
            lock (Gate)
            {
                Recent.Add(line);
                if (Recent.Count > 200) Recent.RemoveAt(0);
                try
                {
                    if (file == null)
                    {
                        file = Path.Combine(Paths.Game, "RageBridge.log");
                        File.WriteAllText(file, "Rage Bridge V log " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + Environment.NewLine);
                    }
                    File.AppendAllText(file, line + Environment.NewLine);
                }
                catch { }
            }
        }

        public static void Error(string where, Exception e)
        {
            Write("ERROR " + where + ": " + e.GetType().Name + ": " + e.Message + Environment.NewLine + e.StackTrace);
        }
    }

    // Thin wrappers over SHVDN3 native calls with Rage <-> GTA vector conversion.
    public static class Nat
    {
        public static T Call<T>(Hash h, params InputArgument[] a) { NativeBridge.RequireScriptThread(); return Function.Call<T>(h, a); }
        public static void Run(Hash h, params InputArgument[] a) { NativeBridge.RequireScriptThread(); Function.Call(h, a); }
        public static GTA.Math.Vector3 V(Rage.Vector3 v) { return new GTA.Math.Vector3(v.X, v.Y, v.Z); }
        public static Rage.Vector3 R(GTA.Math.Vector3 v) { return new Rage.Vector3(v.X, v.Y, v.Z); }
        public static Rage.Vector3 Vec(Hash h, params InputArgument[] a) { return R(Function.Call<GTA.Math.Vector3>(h, a)); }

        // GTA's case-insensitive Jenkins one-at-a-time hash (joaat), identical to GET_HASH_KEY.
        public static uint Joaat(string s)
        {
            if (s == null) return 0;
            uint h = 0;
            foreach (char ch in s.ToLowerInvariant())
            {
                h += (byte)ch; h += h << 10; h ^= h >> 6;
            }
            h += h << 3; h ^= h >> 11; h += h << 15;
            return h;
        }

        // Pointer-style natives (DELETE_ENTITY, REMOVE_BLIP...) take the address of the handle.
        public static void RunWithHandleRef(Hash h, int handle)
        {
            var arg = new OutputArgument(handle);
            Function.Call(h, arg);
        }

        public static void TextComponent(string text)
        {
            if (text == null) text = "";
            for (int i = 0; i < text.Length; i += 99)
                Run(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text.Substring(i, Math.Min(99, text.Length - i)));
        }

        public static bool LoadModel(uint hash, int timeoutMs)
        {
            if (!Call<bool>(Hash.IS_MODEL_IN_CDIMAGE, hash) || !Call<bool>(Hash.IS_MODEL_VALID, hash)) return false;
            Run(Hash.REQUEST_MODEL, hash);
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!Call<bool>(Hash.HAS_MODEL_LOADED, hash))
            {
                if (DateTime.UtcNow > end) return false;
                Rage.GameFiber.Yield();
                Run(Hash.REQUEST_MODEL, hash);
            }
            return true;
        }
    }

    // Keyboard edge detection shared by Game.IsKeyDown: the host samples watched keys once per frame.
    public static class Input
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        static readonly bool[] down = new bool[256];
        static readonly int[] pressedFrame = new int[256];
        static readonly bool[] watched = new bool[256];
        public static int Frame;

        public static bool RawDown(int vk) { return vk > 0 && vk < 256 && (GetAsyncKeyState(vk) & 0x8000) != 0; }

        public static void Sample(int frame)
        {
            Frame = frame;
            for (int k = 1; k < 256; k++)
            {
                if (!watched[k]) continue;
                bool d = RawDown(k);
                if (d && !down[k]) pressedFrame[k] = frame;
                down[k] = d;
            }
        }

        public static bool JustPressed(System.Windows.Forms.Keys key)
        {
            int k = (int)(key & System.Windows.Forms.Keys.KeyCode);
            if (k <= 0 || k >= 256) return false;
            if (!watched[k]) { watched[k] = true; down[k] = RawDown(k); return false; }
            return pressedFrame[k] == Frame && Frame != 0;
        }

        public static List<System.Windows.Forms.Keys> AllDown()
        {
            var l = new List<System.Windows.Forms.Keys>();
            for (int k = 1; k < 256; k++) if (RawDown(k)) l.Add((System.Windows.Forms.Keys)k);
            return l;
        }
    }

    public static class TextUtil
    {
        public static string Join(IEnumerable<string> parts, string sep)
        {
            var sb = new StringBuilder();
            foreach (string p in parts) { if (sb.Length > 0) sb.Append(sep); sb.Append(p); }
            return sb.ToString();
        }
    }
}
