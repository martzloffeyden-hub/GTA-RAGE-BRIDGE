// Callout dispatcher: the LSPDFR callout life cycle (display -> accept with Y -> Process every tick -> End) for
// every callout type plugins register, each run in its own GameFiber attributed to its plugin.
using System;
using System.Collections.Generic;
using System.Linq;
using LSPD_First_Response.Mod.API;
using LSPD_First_Response.Mod.Callouts;
using Rage;

namespace RageBridge
{
    public static class CalloutEngine
    {
        public sealed class Entry
        {
            public Type Type; public string Name, Plugin, Problem; public CalloutProbability Probability;
            public int Played, Failed; public bool Disabled;
        }

        public static readonly List<Entry> Registered = new List<Entry>();
        public static Callout Current;
        public static Entry CurrentEntry;
        public static DateTime PromptUntil;
        static DateTime nextAt = DateTime.MaxValue;
        static bool acceptPending;
        static readonly Random rnd = new Random();
        static readonly Queue<Type> recent = new Queue<Type>();

        public static void Register(Type t)
        {
            if (t == null || !typeof(Callout).IsAssignableFrom(t) || t.IsAbstract) { Log.Write("RegisterCallout ignored: " + t); return; }
            if (Registered.Any(e => e.Type == t)) return;
            var info = (CalloutInfoAttribute)Attribute.GetCustomAttribute(t, typeof(CalloutInfoAttribute));
            var e2 = new Entry
            {
                Type = t, Name = info != null ? info.Name : t.Name, Probability = info != null ? info.CalloutProbability : CalloutProbability.Medium,
                Plugin = PluginManager.NameOf(t.Assembly)
            };
            string gap = Compat.GapFor(t);
            if (gap != null) { e2.Disabled = true; e2.Problem = gap; Log.Write("Callout '" + e2.Name + "' disabled: " + gap); }
            if (Config.DisabledPlugins.Contains(e2.Name)) { e2.Disabled = true; e2.Problem = "disabled in RageBridge.ini"; }
            Registered.Add(e2);
        }

        public static void ScheduleNext()
        {
            nextAt = DateTime.UtcNow.AddSeconds(CalloutRules.NextDelaySeconds(Config.CalloutMinSeconds, Config.CalloutMaxSeconds, rnd));
        }
        public static int SecondsToNext { get { return nextAt == DateTime.MaxValue ? -1 : Math.Max(0, (int)(nextAt - DateTime.UtcNow).TotalSeconds); } }

        public static void Tick()
        {
            if (CurrentEntry != null || !PoliceState.OnDuty || !PoliceState.AvailableForCalls) return;
            if (PulloverEngine.Current != null || PursuitEngine.Active != null) return;
            if (nextAt == DateTime.MaxValue) ScheduleNext();
            if (DateTime.UtcNow < nextAt) return;
            var pool = Registered.Where(e => !e.Disabled && e.Probability != CalloutProbability.Never).ToList();
            if (pool.Count == 0) { ScheduleNext(); return; }
            Entry pick = CalloutRules.Pick(pool, e => CalloutRules.Weight(e.Probability), e => recent.Contains(e.Type), rnd);
            if (pick != null) Start(pick, CalloutCreationSource.Normal);
            else ScheduleNext();
        }

        public static bool ForceStart(string name)
        {
            if (CurrentEntry != null) return false;
            Entry e = Registered.FirstOrDefault(x => !x.Disabled && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
                   ?? Registered.FirstOrDefault(x => !x.Disabled && string.Equals(x.Type.Name, name, StringComparison.OrdinalIgnoreCase));
            if (e == null) { Log.Write("StartCallout: unknown '" + name + "'"); return false; }
            Start(e, CalloutCreationSource.Forced);
            return true;
        }

        public static void StopCurrent() { var c = Current; if (c != null && !c.EndRequested) SafeEnd(c); }
        public static void AcceptPending() { acceptPending = true; }

        static void Start(Entry e, CalloutCreationSource source)
        {
            CurrentEntry = e;
            recent.Enqueue(e.Type); while (recent.Count > 4) recent.Dequeue();
            var f = new GameFiber(() => Lifecycle(e, source), "callout " + e.Name);
            f.OwnerPlugin = e.Plugin;
            f.Start();
        }

        static void Lifecycle(Entry e, CalloutCreationSource source)
        {
            Callout c = null;
            try
            {
                c = (Callout)Activator.CreateInstance(e.Type, true);
                c.CreationSource = source;
                c.AcceptanceState = CalloutAcceptanceState.Pending;
                Current = c;
                LSPD_First_Response.Mod.API.Events.BeforeCalloutDisplayed(c.Handle);
                if (!c.OnBeforeCalloutDisplayed() || !DistanceOk(c))
                {
                    try { c.OnCalloutNotAccepted(); } catch (Exception ex) { Log.Error("OnCalloutNotAccepted " + e.Name, ex); }
                    c.ClearAreaBlips();
                    return;
                }
                e.Played++;
                acceptPending = false;
                PromptUntil = DateTime.UtcNow.AddSeconds(Config.AcceptSeconds);
                LSPD_First_Response.Mod.API.Events.CalloutDisplayed(c.Handle);
                c.OnCalloutDisplayed();
                Ui.ShowCalloutPrompt(c, e);
                bool accepted = false;
                while (DateTime.UtcNow < PromptUntil && PoliceState.OnDuty)
                {
                    if (acceptPending || Game.IsKeyDown(Config.AcceptKey)) { accepted = true; break; }
                    GameFiber.Yield();
                }
                Ui.HideCalloutPrompt();
                if (!accepted)
                {
                    c.AcceptanceState = CalloutAcceptanceState.Ended;
                    c.OnCalloutNotAccepted();
                    c.ClearAreaBlips();
                    LSPD_First_Response.Mod.API.Events.CalloutNotAccepted(c.Handle);
                    return;
                }

                c.ClearAreaBlips();
                c.AcceptanceState = CalloutAcceptanceState.Running;
                LSPD_First_Response.Mod.API.Events.CalloutAccepted(c.Handle);
                Scanner.Play("REPORT_RESPONSE_COPY", null);
                Log.Write("Callout accepted: " + e.Name + " (" + e.Plugin + ")");
                if (!c.OnCalloutAccepted()) { SafeEnd(c); return; }

                while (!c.EndRequested && PoliceState.OnDuty)
                {
                    Safety.Shield(true);
                    if (Game.IsKeyDown(Config.EndCalloutKey)) { Game.DisplayNotification("~b~Call ended~s~ by the officer."); SafeEnd(c); break; }
                    c.Process();
                    GameFiber.Yield();
                }
                if (!c.EndRequested) SafeEnd(c);
                PoliceState.CalloutsDone++;
                PoliceState.Record("Call ended: " + e.Name);
            }
            catch (Fibers.FiberAbortedException) { if (c != null && !c.EndRequested) SafeEnd(c); throw; }
            catch (Exception ex)
            {
                e.Failed++;
                Log.Error("callout " + e.Name, ex);
                if (c != null && !c.EndRequested) SafeEnd(c);
                if (e.Failed >= 3) { e.Disabled = true; e.Problem = "3 errors in game (" + ex.GetType().Name + ")"; }
                Game.DisplayNotification("~o~Rage Bridge~s~: the call ~y~" + e.Name + "~s~ failed and was stopped cleanly.");
            }
            finally
            {
                if (c != null)
                {
                    c.AcceptanceState = CalloutAcceptanceState.Ended;
                    c.ClearAreaBlips();
                    LSPD_First_Response.Mod.API.Events.CalloutFinished(c.Handle);
                }
                Safety.Shield(false);
                Ui.HideCalloutPrompt();
                Current = null;
                CurrentEntry = null;
                ScheduleNext();
            }
        }

        static void SafeEnd(Callout c)
        {
            try { c.End(); } catch (Exception ex) { Log.Error("Callout.End " + c.GetType().Name, ex); c.EndRequested = true; }
        }

        static bool DistanceOk(Callout c)
        {
            Vector3 p = Entities.Player.Position;
            if (c.MinDistance > 0 && p.DistanceTo(c.MinDistancePos) < c.MinDistance) return false;
            if (c.MaxDistance > 0 && p.DistanceTo(c.MaxDistancePos) > c.MaxDistance) return false;
            return true;
        }
    }
}
