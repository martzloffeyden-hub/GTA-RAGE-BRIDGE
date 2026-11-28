// Pursuits: LSPDFR-style suspect flight, visual tracking, escape, surrender and AI cops joining.
using System;
using System.Collections.Generic;
using System.Linq;
using GTA.Native;
using LSPD_First_Response;
using LSPD_First_Response.Mod.API;
using Rage;

namespace RageBridge
{
    public sealed class Pursuit
    {
        public readonly LHandle Handle;
        public readonly List<Ped> Suspects = new List<Ped>();
        public readonly List<Ped> Cops = new List<Ped>();
        public bool Running = true, ActiveForPlayer, CalledIn, Lethal, CopsCanJoin = true;
        readonly Dictionary<int, DateTime> lastSeen = new Dictionary<int, DateTime>();
        readonly Dictionary<int, bool> visual = new Dictionary<int, bool>();
        readonly Dictionary<int, Blip> blips = new Dictionary<int, Blip>();
        readonly DateTime started = DateTime.UtcNow;
        DateTime nextCopScan = DateTime.UtcNow;
        bool announced;

        public Pursuit() { Handle = new LHandle(this); }
        public int Escaped, Caught;
        public TimeSpan Elapsed { get { return DateTime.UtcNow - started; } }

        public void AddSuspect(Ped ped)
        {
            if (ped == null || !ped.IsValid() || Suspects.Contains(ped)) return;
            Suspects.Add(ped);
            lastSeen[ped.H] = DateTime.UtcNow;
            visual[ped.H] = true;
            ped.IsPersistent = true;
            ped.BlockPermanentEvents = true;
            PoliceState.Mark(PoliceState.Stopped, ped, false);
            if (!PursuitEngine.IsAiDisabled(ped)) Flee(ped);
            var b = new Blip(ped) { Color = System.Drawing.Color.Red, Scale = 0.75f, Name = "Suspect" };
            blips[ped.H] = b;
            if (Suspects.Count == 1) LSPD_First_Response.Mod.API.Events.PursuitStarted(Handle);
        }

        void Flee(Ped ped)
        {
            PedPursuitAttributes a = PursuitEngine.AttributesOf(ped);
            int player = Safety.PlayerHandle;
            Vehicle v = ped.CurrentVehicle;
            if (v != null)
            {
                Nat.Run(Hash.SET_DRIVER_ABILITY, ped.H, Math.Min(1f, a.HandlingAbility));
                Nat.Run(Hash.SET_DRIVER_AGGRESSIVENESS, ped.H, 0.8f);
                // mission 8 = flee from target, driving style rushed + ignore lights
                Nat.Run(Hash.TASK_VEHICLE_MISSION_PED_TARGET, ped.H, v.H, player, 8, a.MaxDrivingSpeed, 786468 | 4 | 512, 300f, 15f, true);
            }
            else
            {
                Nat.Run(Hash.SET_PED_FLEE_ATTRIBUTES, ped.H, 0, false);
                Nat.Run(Hash.TASK_SMART_FLEE_PED, ped.H, player, 400f, -1, false, false);
            }
            Nat.Run(Hash.SET_PED_KEEP_TASK, ped.H, true);
        }

        public void AddCop(Ped cop)
        {
            if (cop == null || !cop.IsValid() || Cops.Contains(cop) || cop.IsPlayer) return;
            Cops.Add(cop);
            PoliceState.Mark(PoliceState.BusyCops, cop, true);
            Ped target = Suspects.FirstOrDefault(s => s.IsValid() && s.IsAlive);
            if (target != null) AssignCop(cop, target);
        }

        void AssignCop(Ped cop, Ped target)
        {
            bool armed = Nat.Call<bool>(Hash.IS_PED_ARMED, target.H, 6);
            if (cop.IsInAnyVehicle(false) && target.IsInAnyVehicle(false)) { Nat.Run(Hash.TASK_VEHICLE_CHASE, cop.H, target.H); Nat.Run(Hash.SET_TASK_VEHICLE_CHASE_BEHAVIOR_FLAG, cop.H, 32, true); }
            else if (armed || Lethal) Nat.Run(Hash.TASK_COMBAT_PED, cop.H, target.H, 0, 16);
            else Nat.Run(Hash.TASK_GO_TO_ENTITY, cop.H, target.H, -1, 2.0f, 3.0f, 1073741824, 0);
            cop.KeepTasks = true;
        }

        public void SetActiveForPlayer(bool on)
        {
            ActiveForPlayer = on;
            if (on && !announced)
            {
                announced = true;
                PoliceState.Pursuits++;
                string crime = Scanner.FirstKeyContaining("CRIME", "RESIST") ?? Scanner.FirstKeyContaining("CRIME", "EVAD") ?? Scanner.FirstKeyContaining("CRIME", "FLEE");
                Ped s = Suspects.FirstOrDefault(x => x.IsValid());
                Scanner.Play("ATTENTION_ALL_UNITS WE_HAVE " + (crime ?? "") + " IN_OR_ON_POSITION", s != null ? s.Position : (Vector3?)null);
                Game.DisplayNotification("~r~Pursuit engaged~s~ - " + Suspects.Count + " suspect(s). ~b~" + Config.BackupKey + "~s~: backup.");
            }
        }

        public void CallIn()
        {
            if (CalledIn) return;
            CalledIn = true;
            Ped s = Suspects.FirstOrDefault(x => x.IsValid() && x.IsAlive);
            if (s == null) return;
            Vector3 at = s.Position;
            // model streaming waits frames: never on the host tick
            GameFiber.StartNew(() => Backup.Request(at, EBackupResponseType.Pursuit, EBackupUnitType.LocalUnit, null, false, false, null), "pursuit backup");
        }

        public bool HasVisual(Ped ped) { bool v; return ped != null && visual.TryGetValue(ped.H, out v) && v; }
        public int LostFor(Ped ped) { DateTime t; return ped != null && lastSeen.TryGetValue(ped.H, out t) ? (int)(DateTime.UtcNow - t).TotalMilliseconds : 0; }

        // Hand an un-arrested suspect back to the game: no longer persistent, tasks cleared, wanders off.
        static void Release(Ped s)
        {
            if (!s.IsValid()) return;
            s.BlockPermanentEvents = false;
            s.KeepTasks = false;
            if (s.IsAlive) Nat.Run(Hash.CLEAR_PED_TASKS, s.H);
            s.Dismiss();
        }

        public void Remove(Ped ped)
        {
            if (ped == null) return;
            Suspects.RemoveAll(s => s.H == ped.H);
            Blip b; if (blips.TryGetValue(ped.H, out b)) { b.Delete(); blips.Remove(ped.H); }
        }

        public void Tick()
        {
            if (!Running) return;
            Ped player = Entities.Player;
            foreach (Ped s in Suspects.ToList())
            {
                if (!s.IsValid() || s.IsDead) { Remove(s); continue; }
                if (PoliceState.Has(PoliceState.Arrested, s) || s.IsCuffed) { Caught++; Remove(s); continue; }
                float d = s.DistanceTo(player);
                if (PoliceState.Has(PoliceState.Surrendered, s))
                {
                    // a surrendered suspect left far behind must not keep the pursuit (and callouts) blocked
                    if (d > 200f) { Escaped++; PoliceState.Mark(PoliceState.Surrendered, s, false); Release(s); Remove(s); }
                    continue;
                }
                bool see = d < 30f || (d < 250f && Nat.Call<bool>(Hash.HAS_ENTITY_CLEAR_LOS_TO_ENTITY, player.H, s.H, 17));
                bool before = HasVisual(s);
                if (see) lastSeen[s.H] = DateTime.UtcNow;
                visual[s.H] = see;
                if (see != before) LSPD_First_Response.Mod.API.Events.VisualChanged(Handle, s, see);
                Blip b; if (blips.TryGetValue(s.H, out b)) b.Alpha = see ? 1f : 0.35f;
                if (!see && LostFor(s) > 45000 && d > 180f)
                {
                    Escaped++;
                    LSPD_First_Response.Mod.API.Events.SuspectEscaped(Handle, s, PoliceState.PersonaOf(s), s.IsInAnyVehicle(false));
                    Game.DisplayNotification("~o~Suspect lost~s~ - " + PoliceState.PersonaOf(s).FullName + " got away.");
                    Release(s); Remove(s);
                    continue;
                }
                if (!PursuitEngine.IsAiDisabled(s)) TrySurrender(s, d);
            }
            if (CopsCanJoin && DateTime.UtcNow > nextCopScan)
            {
                nextCopScan = DateTime.UtcNow.AddSeconds(4);
                Ped target = Suspects.FirstOrDefault(x => x.IsValid() && x.IsAlive);
                if (target != null)
                {
                    foreach (Ped c in Cops.ToList()) if (!c.IsValid() || c.IsDead) Cops.Remove(c); else AssignCop(c, target);
                    if (Cops.Count < 4)
                        foreach (GTA.Ped gp in GTA.World.GetNearbyPeds(Nat.V(target.Position), 120f).Take(30))
                        {
                            Ped c = Entities.Ped(gp.Handle);
                            if (c == null || c.IsPlayer || !c.IsAlive || Cops.Contains(c) || !PoliceState.IsCop(c) || PoliceState.Has(PoliceState.BusyCops, c)) continue;
                            AddCop(c);
                            if (Cops.Count >= 4) break;
                        }
                }
                if (!CalledIn && Elapsed.TotalSeconds > 25 && ActiveForPlayer) CallIn();
            }
            if (Suspects.Count == 0) End(Caught > 0 ? "suspects arrested" : "termine");
        }

        void TrySurrender(Ped s, float dist)
        {
            PedPursuitAttributes a = PursuitEngine.AttributesOf(s);
            object o;
            Entities.Flags(s.H).TryGetValue("nextSurrenderRoll", out o);
            if (o is DateTime && DateTime.UtcNow < (DateTime)o) return;
            Entities.Flags(s.H)["nextSurrenderRoll"] = DateTime.UtcNow.AddSeconds(3);
            float chance = 0f;
            Vehicle v = s.CurrentVehicle;
            if (v != null)
            {
                bool burst = false;
                for (int w = 0; w < 6; w++) if (Nat.Call<bool>(Hash.IS_VEHICLE_TYRE_BURST, v.H, w, false)) { burst = true; break; }
                if (v.EngineHealth < 250f || !v.IsDriveable) chance = a.SurrenderChanceCarBadlyDamaged;
                else if (burst && v.Speed < 8f) chance = a.SurrenderChanceTireBurstAndCrashed;
                else if (burst) chance = a.SurrenderChanceTireBurst * a.BurstTireSurrenderMult;
                else if (v.Speed < 2f && dist < 25f) chance = a.SurrenderChancePittedAndSlowedDown;
            }
            else if (dist < 6f) chance = 35f;
            if (chance > 0 && Rng.NextDouble() * 100 < chance) Surrender(s);
        }

        public void Surrender(Ped s)
        {
            PoliceState.Mark(PoliceState.Surrendered, s, true);
            Nat.Run(Hash.CLEAR_PED_TASKS, s.H);
            if (s.IsInAnyVehicle(false)) Nat.Run(Hash.TASK_LEAVE_ANY_VEHICLE, s.H, 0, 0);
            var seq = Entities.Player;
            Nat.Run(Hash.TASK_HANDS_UP, s.H, -1, seq.H, -1, true);
            s.KeepTasks = true;
            Game.DisplaySubtitle("~y~The suspect surrenders.~s~ Approach and press ~b~" + Config.InteractKey + "~s~ to arrest.", 5000);
        }

        public void End(string reason)
        {
            if (!Running) return;
            Running = false;
            foreach (var b in blips.Values) b.Delete();
            blips.Clear();
            foreach (Ped c in Cops) if (c.IsValid()) { PoliceState.Mark(PoliceState.BusyCops, c, false); Nat.Run(Hash.CLEAR_PED_TASKS, c.H); c.KeepTasks = false; }
            foreach (Ped s in Suspects) if (s.IsValid() && !PoliceState.Has(PoliceState.Arrested, s)) Release(s);
            LSPD_First_Response.Mod.API.Events.PursuitEnded(Handle);
            if (ActiveForPlayer) Game.DisplayNotification("~b~Pursuit over~s~: " + reason + ".");
            PursuitEngine.Forget(this);
        }
    }

    public static class PursuitEngine
    {
        static readonly List<Pursuit> pursuits = new List<Pursuit>();
        static readonly Dictionary<int, PedPursuitAttributes> attrs = new Dictionary<int, PedPursuitAttributes>();
        static readonly HashSet<int> aiDisabled = new HashSet<int>();
        static DateTime nextTick;

        public static Pursuit Create() { var p = new Pursuit(); pursuits.Add(p); return p; }
        public static Pursuit Of(LHandle h) { return h == null ? null : h.Target as Pursuit; }
        public static Pursuit Active { get { return pursuits.FirstOrDefault(p => p.Running && p.ActiveForPlayer) ?? pursuits.FirstOrDefault(p => p.Running && p.Suspects.Count > 0); } }
        public static IEnumerable<Pursuit> All { get { return pursuits; } }
        public static Pursuit PursuitOf(Ped ped) { return ped == null ? null : pursuits.FirstOrDefault(p => p.Running && p.Suspects.Any(s => s.H == ped.H)); }
        public static void RemovePed(Ped ped) { foreach (var p in pursuits.ToList()) p.Remove(ped); }
        public static void Forget(Pursuit p) { pursuits.Remove(p); }
        public static bool IsAiDisabled(Ped ped) { return ped != null && aiDisabled.Contains(ped.H); }
        public static void SetAiDisabled(Ped ped, bool on) { if (ped == null) return; if (on) aiDisabled.Add(ped.H); else aiDisabled.Remove(ped.H); }
        public static PedPursuitAttributes AttributesOf(Ped ped)
        {
            if (ped == null) return new PedPursuitAttributes();
            PedPursuitAttributes a;
            if (!attrs.TryGetValue(ped.H, out a)) attrs[ped.H] = a = new PedPursuitAttributes();
            return a;
        }

        // Called by the host each frame; work is throttled to 4 Hz (Iris Xe budget).
        public static void Tick()
        {
            if (DateTime.UtcNow < nextTick) return;
            nextTick = DateTime.UtcNow.AddMilliseconds(250);
            foreach (var p in pursuits.ToList())
            {
                try { p.Tick(); }
                catch (Exception e) { Log.Error("pursuit tick", e); p.End("error"); }
            }
        }

        public static void EndAll() { foreach (var p in pursuits.ToList()) p.End("end of duty"); }
    }
}
