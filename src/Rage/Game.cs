// Rage Bridge V - Game, World, console and misc RPH statics.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using GTA.Native;
using RageBridge;

namespace Rage
{
    public sealed class Player
    {
        internal Player() { }
        public Ped Character { get { return Entities.Player; } }
        public string Name { get { return Nat.Call<string>(Hash.GET_PLAYER_NAME, Nat.Call<int>(Hash.PLAYER_ID)) ?? "Player"; } }
        public int WantedLevel
        {
            get { return Nat.Call<int>(Hash.GET_PLAYER_WANTED_LEVEL, Nat.Call<int>(Hash.PLAYER_ID)); }
            set { int id = Nat.Call<int>(Hash.PLAYER_ID); Nat.Run(Hash.SET_PLAYER_WANTED_LEVEL, id, value, false); Nat.Run(Hash.SET_PLAYER_WANTED_LEVEL_NOW, id, false); }
        }
        public bool IsDead { get { return Nat.Call<bool>(Hash.IS_PLAYER_DEAD, Nat.Call<int>(Hash.PLAYER_ID)); } }
        public bool IsPoliceIgnoring { set { Nat.Run(Hash.SET_POLICE_IGNORE_PLAYER, Nat.Call<int>(Hash.PLAYER_ID), value); } }
    }

    public sealed class GameConsole
    {
        internal GameConsole() { }
        public bool IsOpen { get { return false; } }
        public void Print(string text) { Log.Write("[console] " + text); }
        public void Print() { }
    }

    public sealed class KeyboardState
    {
        readonly ICollection<Keys> pressed;
        internal KeyboardState(ICollection<Keys> pressed) { this.pressed = pressed; }
        public ICollection<Keys> PressedKeys { get { return pressed; } }
        public bool IsDown(Keys k) { return pressed.Contains(k); }
    }

    // RPH draws through its own Direct3D hook; the bridge has none, so texture drawing is a no-op (the game's own
    // natives, which RAGENativeUI mostly uses, still render).
    public sealed class Texture
    {
        public System.Drawing.Size Size { get { return System.Drawing.Size.Empty; } }
    }
    public sealed class Graphics
    {
        internal Graphics() { }
        public void DrawTexture(Texture texture, float x, float y, float width, float height) { }
        public void DrawRectangle(System.Drawing.RectangleF rect, System.Drawing.Color color) { }
        public void DrawText(string text, string font, float size, System.Drawing.PointF position, System.Drawing.Color color) { }
    }
    public sealed class GraphicsEventArgs : EventArgs
    {
        static readonly Graphics G = new Graphics();
        public Graphics Graphics { get { return G; } }
    }

    // RPH runs the action when the plugin unloads; the bridge runs it when it shuts down or unloads the plugin.
    public sealed class StaticFinalizer
    {
        public StaticFinalizer(Action action) { RageBridge.PluginManager.AddFinalizer(action); }
    }

    public static class Game
    {
        static readonly GameConsole console = new GameConsole();
        static readonly Player player = new Player();

        public static event EventHandler<GraphicsEventArgs> RawFrameRender;
        public static event EventHandler<GraphicsEventArgs> FrameRender;
        internal static void RaiseFrame()
        {
            var a = new GraphicsEventArgs();
            var h1 = FrameRender; if (h1 != null) Safe(h1, a);
            var h2 = RawFrameRender; if (h2 != null) Safe(h2, a);
        }
        static void Safe(EventHandler<GraphicsEventArgs> h, GraphicsEventArgs a)
        {
            foreach (EventHandler<GraphicsEventArgs> d in h.GetInvocationList())
            {
                try { d(null, a); }
                catch (Exception e) { Log.Error("FrameRender handler " + d.Method.DeclaringType, e); }
            }
        }

        public static GameConsole Console { get { return console; } }
        public static Player LocalPlayer { get { return player; } }

        public static bool IsKeyDown(Keys key) { return Input.JustPressed(key); }
        public static bool IsKeyDownRightNow(Keys key) { return Input.RawDown((int)(key & Keys.KeyCode)); }
        public static KeyboardState GetKeyboardState() { return new KeyboardState(Input.AllDown()); }
        public static bool IsControlPressed(int index, GameControl control) { return Nat.Call<bool>(Hash.IS_CONTROL_PRESSED, index, (int)control); }
        public static bool IsControlJustPressed(int index, GameControl control) { return Nat.Call<bool>(Hash.IS_CONTROL_JUST_PRESSED, index, (int)control); }
        public static bool IsControlJustReleased(int index, GameControl control) { return Nat.Call<bool>(Hash.IS_CONTROL_JUST_RELEASED, index, (int)control); }
        public static void DisableControlAction(int index, GameControl control, bool disable) { if (disable) Nat.Run(Hash.DISABLE_CONTROL_ACTION, index, (int)control, true); }

        public static System.Drawing.Size Resolution { get { return GTA.UI.Screen.Resolution; } }
        public static float FrameTime { get { return Nat.Call<float>(Hash.GET_FRAME_TIME); } }
        public static uint FrameCount { get { return (uint)Nat.Call<int>(Hash.GET_FRAME_COUNT); } }
        public static uint GameTime { get { return (uint)Nat.Call<int>(Hash.GET_GAME_TIMER); } }
        static readonly Stopwatch clock = Stopwatch.StartNew();
        public static ulong TickCount { get { return (ulong)clock.ElapsedMilliseconds; } }
        // Report the RPH build installed on this PC: plugins refuse to load under a lower version.
        public static Version ProductVersion { get { return new Version(1, 131, 1424, 17745); } }
        public static string ProductName { get { return "RAGE Plugin Hook (Rage Bridge V)"; } }
        public static bool IsPaused
        {
            get { return Nat.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE); }
            set { Nat.Run(Hash.SET_GAME_PAUSED, value); }
        }
        public static bool IsLoading { get { return Nat.Call<bool>(Hash.GET_IS_LOADING_SCREEN_ACTIVE); } }
        public static float TimeScale { set { Nat.Run(Hash.SET_TIME_SCALE, value); } }

        public static uint GetHashKey(string s) { return Nat.Joaat(s); }
        public static string GetLocalizedString(string key) { return Nat.Call<string>(Hash.GET_FILENAME_FOR_AUDIO_CONVERSATION, key) ?? key; }

        public static uint DisplayNotification(string text)
        {
            Nat.Run(Hash.BEGIN_TEXT_COMMAND_THEFEED_POST, "STRING");
            Nat.TextComponent(text);
            return (uint)Nat.Call<int>(Hash.END_TEXT_COMMAND_THEFEED_POST_TICKER, false, true);
        }
        public static uint DisplayNotification(string txd, string txn, string title, string subtitle, string text)
        {
            if (!Nat.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, txd)) Nat.Run(Hash.REQUEST_STREAMED_TEXTURE_DICT, txd, false);
            Nat.Run(Hash.BEGIN_TEXT_COMMAND_THEFEED_POST, "STRING");
            Nat.TextComponent(text);
            Nat.Run(Hash.END_TEXT_COMMAND_THEFEED_POST_MESSAGETEXT, txd, txn, false, 0, title ?? "", subtitle ?? "");
            return (uint)Nat.Call<int>(Hash.END_TEXT_COMMAND_THEFEED_POST_TICKER, false, true);
        }
        public static void RemoveNotification(uint handle) { Nat.Run(Hash.THEFEED_REMOVE_ITEM, (int)handle); }
        public static void DisplayHelp(string text) { DisplayHelp(text, 5000); }
        public static void DisplayHelp(string text, bool keepDisplaying) { DisplayHelp(text, keepDisplaying ? -1 : 5000); }
        public static void DisplayHelp(string text, int ms) { GTA.UI.Screen.ShowHelpText(text ?? "", ms, true, false); }
        public static void HideHelp() { Nat.Run(Hash.CLEAR_ALL_HELP_MESSAGES); }
        public static void DisplaySubtitle(string text) { DisplaySubtitle(text, 2500); }
        public static void DisplaySubtitle(string text, int ms) { GTA.UI.Screen.ShowSubtitle(text ?? "", ms); }

        public static void FadeScreenIn(int ms) { FadeScreenIn(ms, false); }
        public static void FadeScreenIn(int ms, bool wait) { Nat.Run(Hash.DO_SCREEN_FADE_IN, ms); if (wait) GameFiber.Sleep(ms); }
        public static void FadeScreenOut(int ms) { FadeScreenOut(ms, false); }
        public static void FadeScreenOut(int ms, bool wait) { Nat.Run(Hash.DO_SCREEN_FADE_OUT, ms); if (wait) GameFiber.Sleep(ms); }
        public static bool IsScreenFadedOut { get { return Nat.Call<bool>(Hash.IS_SCREEN_FADED_OUT); } }

        public static void LogTrivial(string text) { Log.Write(Who() + text); }
        public static void LogTrivialDebug(string text) { Log.Write(Who() + text); }
        public static void LogVerbose(string text) { Log.Write(Who() + text); }
        public static void LogVerboseDebug(string text) { Log.Write(Who() + text); }
        public static void LogExtremelyVerbose(string text) { }
        static string Who() { var f = GameFiber.current; return f != null && f.OwnerPlugin != null ? f.OwnerPlugin + ": " : ""; }

        public static void SetRelationshipBetweenRelationshipGroups(RelationshipGroup a, RelationshipGroup b, Relationship r)
        {
            Nat.Run(Hash.SET_RELATIONSHIP_BETWEEN_GROUPS, (int)r, a.Hash, b.Hash);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void AddConsoleCommands() { ConsoleCommands.Register(Assembly.GetCallingAssembly()); }
        public static void AddConsoleCommands(Type[] types) { ConsoleCommands.Register(types); }

        public static IntPtr GetScriptGlobalVariableAddress(int index) { return GTA.Native.GlobalVariable.Get(index).MemoryAddress; }
        public static IntPtr FindPattern(string pattern) { return Memory.FindPattern(pattern, IntPtr.Zero); }
        public static IntPtr FindPattern(string pattern, IntPtr start) { return Memory.FindPattern(pattern, start); }
    }

    public static class World
    {
        public static Blip[] GetAllBlips()
        {
            return GTA.World.GetAllBlips().Select(b => Blip.FromHandle(b.Handle)).ToArray();
        }
        public static Ped[] GetAllPeds() { return GTA.World.GetAllPeds().Select(p => Entities.Ped(p.Handle)).Where(p => p != null).ToArray(); }
        public static Vehicle[] GetAllVehicles() { return GTA.World.GetAllVehicles().Select(v => Entities.Vehicle(v.Handle)).Where(v => v != null).ToArray(); }
        public static Object[] GetAllObjects() { return GTA.World.GetAllProps().Select(o => Entities.Prop(o.Handle)).Where(o => o != null).ToArray(); }
        public static Entity[] GetAllEntities() { return GetAllPeds().Cast<Entity>().Concat(GetAllVehicles()).Concat(GetAllObjects()).ToArray(); }

        // Flag bits seen in installed plugins: 256 = human peds, 1023 = everything. Unknown bits fall back to
        // "vehicles if any of the low byte is set, peds if 256/512, objects if 1024".
        public static Entity[] GetEntities(Vector3 position, float radius, GetEntitiesFlags flags)
        {
            ulong f = (ulong)flags;
            var list = new List<Entity>();
            var c = Nat.V(position);
            int player = Safety.PlayerHandle;
            int playerCar = Nat.Call<bool>(Hash.IS_PED_IN_ANY_VEHICLE, player, false) ? Nat.Call<int>(Hash.GET_VEHICLE_PED_IS_IN, player, false) : 0;
            if ((f & 0x300) != 0)
                foreach (GTA.Ped p in GTA.World.GetNearbyPeds(c, radius))
                {
                    bool human = Nat.Call<bool>(Hash.IS_PED_HUMAN, p.Handle);
                    if (human && (f & 0x100) == 0) continue;
                    if (!human && (f & 0x200) == 0) continue;
                    if ((f & 0x10000) != 0 && p.Handle == player) continue;
                    list.Add(Entities.Ped(p.Handle));
                }
            if ((f & 0xFF) != 0)
                foreach (GTA.Vehicle v in GTA.World.GetNearbyVehicles(c, radius))
                {
                    if ((f & 0x20000) != 0 && v.Handle == playerCar) continue;
                    list.Add(Entities.Vehicle(v.Handle));
                }
            if ((f & 0x400) != 0)
                foreach (GTA.Prop o in GTA.World.GetNearbyProps(c, radius)) list.Add(Entities.Prop(o.Handle));
            return list.Where(e => e != null).ToArray();
        }

        public static Vector3 GetNextPositionOnStreet(Vector3 position) { return Nat.R(GTA.World.GetNextPositionOnStreet(Nat.V(position), false)); }
        public static Vector3 GetNextPositionOnStreet(Vector3 position, bool unoccupied) { return Nat.R(GTA.World.GetNextPositionOnStreet(Nat.V(position), unoccupied)); }
        public static string GetStreetName(Vector3 position) { return GTA.World.GetStreetName(Nat.V(position)); }
        public static float? GetGroundZ(Vector3 position, bool ignoreWater, bool ignoreObjects)
        {
            var z = new OutputArgument();
            bool ok = Nat.Call<bool>(Hash.GET_GROUND_Z_FOR_3D_COORD, position.X, position.Y, position.Z, z, ignoreWater, false);
            return ok ? z.GetResult<float>() : (float?)null;
        }
        public static TimeSpan TimeOfDay
        {
            get { return new TimeSpan(Nat.Call<int>(Hash.GET_CLOCK_HOURS), Nat.Call<int>(Hash.GET_CLOCK_MINUTES), Nat.Call<int>(Hash.GET_CLOCK_SECONDS)); }
            set { Nat.Run(Hash.SET_CLOCK_TIME, value.Hours, value.Minutes, value.Seconds); }
        }
        public static string GetZoneName(Vector3 position) { return Nat.Call<string>(Hash.GET_NAME_OF_ZONE, position.X, position.Y, position.Z); }
        public static void SpawnExplosion(Vector3 pos, int type, float radius, bool audible, bool invisible, float shake)
        {
            // noDamage when the blast would reach the player (user rule: mods never kill the player)
            bool nearPlayer = Entities.Player.DistanceTo(pos) < radius + 10f;
            Nat.Run(Hash.ADD_EXPLOSION, pos.X, pos.Y, pos.Z, type, radius, audible, invisible, shake, nearPlayer);
        }
    }

    namespace Attributes
    {
        [AttributeUsage(AttributeTargets.Method)]
        public sealed class ConsoleCommandAttribute : Attribute
        {
            public ConsoleCommandAttribute() { }
            public ConsoleCommandAttribute(string description) { Description = description; }
            public string Description { get; set; }
            public string Name { get; set; }
        }
        [AttributeUsage(AttributeTargets.Parameter)]
        public sealed class ConsoleCommandParameterAttribute : Attribute
        {
            public ConsoleCommandParameterAttribute() { }
            public ConsoleCommandParameterAttribute(string description) { Description = description; }
            public string Description { get; set; }
        }
        [AttributeUsage(AttributeTargets.Assembly)]
        public sealed class PluginAttribute : Attribute
        {
            public PluginAttribute(string name) { Name = name; }
            public string Name { get; set; }
            public string Description { get; set; }
            public string Author { get; set; }
            public string EntryPoint { get; set; }
            public string ExitPoint { get; set; }
            public bool PrefersSingleInstance { get; set; }
        }
    }
}

namespace RageBridge
{
    // Plugin [ConsoleCommand] methods, listed in the bridge console page so parameterless ones can be run.
    public static class ConsoleCommands
    {
        public static readonly List<MethodInfo> All = new List<MethodInfo>();
        public static void Register(Assembly a)
        {
            if (a == null) return;
            Type[] types;
            try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }
            Register(types);
        }
        public static void Register(Type[] types)
        {
            foreach (Type t in types)
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    if (m.GetCustomAttributes(typeof(Rage.Attributes.ConsoleCommandAttribute), false).Length > 0 && !All.Contains(m)) All.Add(m);
        }
    }

    public static class Memory
    {
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] static extern int VirtualQuery(IntPtr addr, out MBI info, IntPtr size);
        [StructLayout(LayoutKind.Sequential)]
        struct MBI { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public IntPtr RegionSize; public uint State, Protect, Type; }
        const uint MEM_COMMIT = 0x1000, PAGE_NOACCESS = 0x01, PAGE_GUARD = 0x100;

        // Byte pattern scan over GTA5.exe ("48 8B 0D ? ? ? ?" with ?/?? as wildcards), as RPH's FindPattern does.
        // Walks committed, readable regions only: reading a guard/no-access page would crash the game.
        public static unsafe IntPtr FindPattern(string pattern, IntPtr start)
        {
            try
            {
                string[] parts = pattern.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var bytes = new int[parts.Length];
                for (int i = 0; i < parts.Length; i++) bytes[i] = parts[i].StartsWith("?") ? -1 : Convert.ToInt32(parts[i], 16);
                long baseAddr = GetModuleHandle(null).ToInt64();
                long end = baseAddr + Process.GetCurrentProcess().MainModule.ModuleMemorySize;
                long addr = start == IntPtr.Zero ? baseAddr : start.ToInt64() + 1;
                while (addr < end)
                {
                    MBI mbi;
                    if (VirtualQuery(new IntPtr(addr), out mbi, new IntPtr(Marshal.SizeOf(typeof(MBI)))) == 0) break;
                    long regionEnd = Math.Min(end, mbi.BaseAddress.ToInt64() + mbi.RegionSize.ToInt64());
                    bool readable = mbi.State == MEM_COMMIT && (mbi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) == 0 && mbi.Protect != 0;
                    if (readable)
                    {
                        byte* p = (byte*)0;
                        for (long i = addr; i <= regionEnd - bytes.Length; i++)
                        {
                            int j = 0;
                            for (; j < bytes.Length; j++) if (bytes[j] >= 0 && p[i + j] != bytes[j]) break;
                            if (j == bytes.Length) return new IntPtr(i);
                        }
                    }
                    addr = regionEnd;
                }
            }
            catch (Exception e) { Log.Error("FindPattern", e); }
            return IntPtr.Zero;
        }
    }
}
