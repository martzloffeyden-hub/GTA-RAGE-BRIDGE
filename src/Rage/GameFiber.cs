// Rage Bridge V - GameFiber on top of SHVDN3 scripts. RPH runs each fiber as a cooperative Win32 fiber on the game
// thread; here each running fiber borrows a pooled SHVDN script (its own thread, scheduled one at a time by SHVDN),
// so GameFiber.Sleep/Yield map onto Script.Wait and natives stay legal inside the fiber.
using System;
using System.Collections.Generic;
using System.Threading;
using RageBridge;

namespace Rage
{
    public sealed class GameFiber
    {
        internal readonly ThreadStart Body;
        readonly string name;
        internal volatile bool AbortRequested;
        internal volatile bool Finished;
        internal string OwnerPlugin;

        [ThreadStatic] internal static GameFiber current;

        public GameFiber(ThreadStart start) : this(start, null) { }
        public GameFiber(ThreadStart start, string name)
        {
            Body = start;
            this.name = name ?? ("fiber#" + Interlocked.Increment(ref counter));
            OwnerPlugin = current != null ? current.OwnerPlugin : Fibers.LoadingPlugin;
        }
        static int counter;

        public string Name { get { return name; } }
        public bool IsAlive { get { return !Finished; } }
        public bool IsHibernating { get { return false; } }
        public static GameFiber CurrentFiber { get { return current; } }
        public static bool CanSleepNow { get { return Fibers.OnScriptThread; } }

        int started;
        public void Start() { if (Interlocked.Exchange(ref started, 1) == 0) Fibers.Enqueue(this); }
        public static GameFiber StartNew(ThreadStart start) { return StartNew(start, null); }
        public static GameFiber StartNew(ThreadStart start, string name)
        {
            var f = new GameFiber(start, name);
            f.Start();
            return f;
        }
        public static GameFiber ExecuteNewWhile(ThreadStart start, Func<bool> condition)
        {
            return StartNew(delegate { while (condition()) { start(); Yield(); } });
        }

        public static void Yield() { Fibers.Wait(0); }
        public static void Sleep(int ms) { Fibers.Wait(ms); }
        public static void Wait(int ms) { Fibers.Wait(ms); }
        public static void SleepWhile(Func<bool> condition, int timeout) { WaitWhile(condition, timeout); }
        public static void SleepUntil(Func<bool> condition, int timeout) { WaitUntil(condition, timeout); }
        public static void WaitUntil(Func<bool> condition) { WaitUntil(condition, -1); }
        public static void WaitUntil(Func<bool> condition, int timeout)
        {
            DateTime end = timeout < 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMilliseconds(timeout);
            while (!condition() && DateTime.UtcNow < end) Yield();
        }
        public static void WaitWhile(Func<bool> condition) { WaitWhile(condition, -1); }
        public static void WaitWhile(Func<bool> condition, int timeout)
        {
            DateTime end = timeout < 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMilliseconds(timeout);
            while (condition() && DateTime.UtcNow < end) Yield();
        }

        public void Abort()
        {
            AbortRequested = true;
            if (current == this) throw new Fibers.FiberAbortedException();
        }
        public void Wake() { }
        public static void Hibernate() { Yield(); }
        public override string ToString() { return name; }
    }
}

namespace RageBridge
{
    public static class Fibers
    {
        public sealed class FiberAbortedException : Exception { public FiberAbortedException() : base("GameFiber aborted") { } }

        static readonly Queue<Rage.GameFiber> pending = new Queue<Rage.GameFiber>();
        static readonly List<Rage.GameFiber> running = new List<Rage.GameFiber>();
        static int hostCount, idleHosts;
        [ThreadStatic] static bool scriptThread;
        // Set while a plugin's entry point runs, so fibers it starts are attributed to it (for crash isolation).
        public static string LoadingPlugin;

        public static bool OnScriptThread { get { return scriptThread; } }
        public static void MarkScriptThread() { scriptThread = true; }
        public static int RunningCount { get { lock (pending) return running.Count; } }
        public static int PendingCount { get { lock (pending) return pending.Count; } }
        public static int HostCount { get { return hostCount; } }

        public static void Enqueue(Rage.GameFiber f) { lock (pending) pending.Enqueue(f); }

        internal static Rage.GameFiber Take()
        {
            lock (pending)
            {
                if (pending.Count == 0) return null;
                var f = pending.Dequeue();
                running.Add(f);
                return f;
            }
        }
        internal static void Done(Rage.GameFiber f) { lock (pending) running.Remove(f); f.Finished = true; }

        // Called by the main host every frame: grow the host pool when fibers wait for a thread.
        public static void EnsureHosts()
        {
            int want;
            lock (pending) want = pending.Count - idleHosts;
            for (int i = 0; i < want && hostCount < 96; i++)
            {
                GTA.Script.InstantiateScript<FiberHost>();
                hostCount++;
                idleHosts++;
            }
            if (want > 0 && hostCount >= 96 && !capWarned) { capWarned = true; Log.Write("Fiber pool full (96): " + want + " fiber(s) waiting for a free host"); }
        }
        static bool capWarned;
        internal static void HostIdle(bool idle) { lock (pending) idleHosts += idle ? 1 : -1; }

        public static void Wait(int ms)
        {
            Rage.GameFiber f = Rage.GameFiber.current;
            if (scriptThread) GTA.Script.Wait(Math.Max(0, ms));
            else Thread.Sleep(Math.Max(1, ms));
            if (f != null && f.AbortRequested) throw new FiberAbortedException();
        }

        // Plugin crash isolation: abort every fiber a plugin started.
        public static void AbortOwnedBy(string plugin)
        {
            lock (pending)
            {
                foreach (var f in running) if (f.OwnerPlugin == plugin) f.AbortRequested = true;
                var keep = new Queue<Rage.GameFiber>();
                while (pending.Count > 0) { var f = pending.Dequeue(); if (f.OwnerPlugin == plugin) f.Finished = true; else keep.Enqueue(f); }
                while (keep.Count > 0) pending.Enqueue(keep.Dequeue());
            }
        }

        public static void AbortAll()
        {
            lock (pending)
            {
                foreach (var f in running) f.AbortRequested = true;
                while (pending.Count > 0) pending.Dequeue().Finished = true;
            }
        }
    }

    // One pooled SHVDN script = one fiber at a time. Not auto-instantiated: the main host spawns them on demand.
    [GTA.ScriptAttributes(NoDefaultInstance = true)]
    public sealed class FiberHost : GTA.Script
    {
        bool idle = true;
        public FiberHost()
        {
            Interval = 0;
            Tick += OnTick;
        }

        void OnTick(object sender, EventArgs e)
        {
            Fibers.MarkScriptThread();
            if (!Host.Active) { Wait(250); return; }
            Rage.GameFiber f = Fibers.Take();
            if (f == null) { Wait(60); return; }
            if (idle) { idle = false; Fibers.HostIdle(false); }
            Rage.GameFiber.current = f;
            try
            {
                if (!f.AbortRequested) f.Body();
            }
            catch (Fibers.FiberAbortedException) { }
            catch (ThreadAbortException) { throw; }
            catch (Exception ex)
            {
                Log.Error("fiber " + f.Name + (f.OwnerPlugin != null ? " (" + f.OwnerPlugin + ")" : ""), ex);
                PluginManager.ReportCrash(f.OwnerPlugin, ex);
            }
            finally
            {
                Rage.GameFiber.current = null;
                Fibers.Done(f);
                if (!idle) { idle = true; Fibers.HostIdle(true); }
            }
        }
    }
}
