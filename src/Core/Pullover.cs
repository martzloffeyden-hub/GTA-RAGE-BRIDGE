// Traffic stops: Shift behind a car in a police vehicle -> the driver pulls over, the officer walks up,
// LSPDFR pullover events fire (RiskierTrafficStops and other plugins hook them), the interaction menu handles the rest.
using System;
using System.Linq;
using GTA.Native;
using LSPD_First_Response.Mod.API;
using Rage;

namespace RageBridge
{
    public sealed class Pullover
    {
        public enum Stage { Signalling, Stopped, Approached, Ended }
        public readonly LHandle Handle;
        public readonly Vehicle Vehicle;
        public readonly Ped Driver;
        public Stage State = Stage.Signalling;
        readonly DateTime started = DateTime.UtcNow;
        DateTime slowSince = DateTime.MaxValue;
        Blip blip;

        public Pullover(Vehicle v, Ped driver) { Handle = new LHandle(this); Vehicle = v; Driver = driver; }

        public void Begin(bool parked)
        {
            Driver.IsPersistent = true; Vehicle.IsPersistent = true;
            Driver.BlockPermanentEvents = true;
            PoliceState.Mark(PoliceState.Stopped, Driver, true);
            blip = new Blip(Vehicle) { Color = System.Drawing.Color.FromArgb(240, 200, 80), Scale = 0.7f, Name = "Traffic stop" };
            var p = PoliceState.PersonaOf(Driver); p.TimesStopped++;
            if (parked) { StopNow(); }
            else
            {
                // Pull to the right shoulder ~25 m ahead, then wait.
                Vector3 side = Vehicle.GetOffsetPosition(new Vector3(3.2f, 25f, 0f));
                Nat.Run(Hash.TASK_VEHICLE_PARK, Driver.H, Vehicle.H, side.X, side.Y, side.Z, Vehicle.Heading, 0, 20f, true);
            }
            LSPD_First_Response.Mod.API.Events.PulloverStarted(Handle);
            Game.DisplayHelp("Stop in progress. Approach the driver and press ~INPUT_CONTEXT~ (" + Config.InteractKey + "). ~b~" + Config.TrafficStopKey + "~s~ to cancel.", 6000);
        }

        void StopNow()
        {
            Nat.Run(Hash.TASK_VEHICLE_TEMP_ACTION, Driver.H, Vehicle.H, 1, 10000000);
            Nat.Run(Hash.SET_VEHICLE_ENGINE_ON, Vehicle.H, true, true, false);
            Driver.KeepTasks = true;
            State = Stage.Stopped;
            LSPD_First_Response.Mod.API.Events.PulloverDriverStopped(Handle);
        }

        public void Tick()
        {
            if (State == Stage.Ended) return;
            Ped player = Entities.Player;
            if (!Vehicle.IsValid() || !Driver.IsValid() || Driver.IsDead) { End(false); return; }
            if (PursuitEngine.PursuitOf(Driver) != null || PoliceState.Has(PoliceState.Arrested, Driver)) { End(false); return; }
            if (player.DistanceTo(Vehicle) > 120f) { Game.DisplayNotification("~o~Stop abandoned~s~ (too far)."); End(false); return; }
            if (State == Stage.Signalling)
            {
                if (Vehicle.Speed < 1.0f) { if (slowSince == DateTime.MaxValue) slowSince = DateTime.UtcNow; }
                else slowSince = DateTime.MaxValue;
                if ((slowSince != DateTime.MaxValue && (DateTime.UtcNow - slowSince).TotalSeconds > 1.2) || (DateTime.UtcNow - started).TotalSeconds > 14) StopNow();
                return;
            }
            // Driver took off after stopping without being released: that is a pursuit.
            if (Driver.IsInVehicle(Vehicle, false) && Vehicle.Speed > 9f && State != Stage.Ended)
            {
                Pursuit p = PursuitEngine.Create();
                p.AddSuspect(Driver);
                p.SetActiveForPlayer(true);
                End(false);
                return;
            }
            if (State == Stage.Stopped && player.IsOnFoot && player.DistanceTo(Vehicle.GetOffsetPosition(new Vector3(-1.4f, 0.6f, 0f))) < 3.2f)
            {
                State = Stage.Approached;
                LSPD_First_Response.Mod.API.Events.PulloverOfficerApproachDriver(Handle);
                LSPD_First_Response.Mod.API.Events.TalkingAvailable(Handle, Driver);
            }
        }

        public void AskToLeave()
        {
            if (!Driver.IsInAnyVehicle(false)) return;
            LSPD_First_Response.Mod.API.Events.AskedToLeave(Handle, Driver, Vehicle);
            Nat.Run(Hash.TASK_LEAVE_VEHICLE, Driver.H, Vehicle.H, 256);
        }

        public void Release()
        {
            Game.DisplaySubtitle("~b~Officer:~s~ You may go. Drive safely.", 3000);
            End(true);
        }

        public void End(bool normal)
        {
            if (State == Stage.Ended) return;
            State = Stage.Ended;
            if (blip != null) blip.Delete();
            bool keep = Driver.IsValid() && (PoliceState.Has(PoliceState.Arrested, Driver) || PursuitEngine.PursuitOf(Driver) != null);
            if (Driver.IsValid() && !keep)
            {
                PoliceState.Mark(PoliceState.Stopped, Driver, false);
                Driver.BlockPermanentEvents = false; Driver.KeepTasks = false;
                if (!Driver.IsInVehicle(Vehicle, false)) Nat.Run(Hash.TASK_ENTER_VEHICLE, Driver.H, Vehicle.H, -1, -1, 1f, 1, 0);
                else Nat.Run(Hash.TASK_VEHICLE_DRIVE_WANDER, Driver.H, Vehicle.H, 15f, 786603);
                Driver.Dismiss(); Vehicle.Dismiss();
            }
            LSPD_First_Response.Mod.API.Events.PulloverEnded(Handle, normal);
            if (PulloverEngine.Current == this) PulloverEngine.Current = null;
        }
    }

    public static class PulloverEngine
    {
        public static Pullover Current;
        public static Pullover Of(LHandle h) { return h == null ? null : h.Target as Pullover; }

        public static Pullover Start(Vehicle v, bool parked)
        {
            if (v == null || !v.IsValid() || Current != null) return null;
            Ped d = v.Driver;
            if (d == null || d.IsPlayer || !d.IsAlive || PoliceState.Has(PoliceState.NoPullover, d)) return null;
            Current = new Pullover(v, d);
            Current.Begin(parked);
            return Current;
        }

        // Player pressed the traffic stop key in a police vehicle: target the car right ahead.
        public static void TryFromPlayer()
        {
            if (Current != null) { Current.End(false); Game.DisplayNotification("Traffic stop cancelled."); return; }
            Ped player = Entities.Player;
            Vehicle mine = player.CurrentVehicle;
            if (mine == null || !mine.IsPoliceVehicle) { Game.DisplayHelp("A ~b~police vehicle~s~ is required for a traffic stop."); return; }
            Vehicle best = null; float bestScore = float.MaxValue;
            Vector3 fwd = mine.ForwardVector, me = mine.Position;
            foreach (GTA.Vehicle gv in GTA.World.GetNearbyVehicles(Nat.V(me), 40f))
            {
                if (gv.Handle == mine.H) continue;
                Vehicle v = Entities.Vehicle(gv.Handle);
                if (v == null || v.Driver == null || v.Driver.IsPlayer) continue;
                Vector3 to = v.Position - me;
                float along = Vector3.Dot(to, fwd), dist = to.Length();
                if (along < 3f || along / dist < 0.85f) continue; // in front, within ~30 degrees
                if (dist < bestScore) { bestScore = dist; best = v; }
            }
            if (best == null) { Game.DisplayHelp("No vehicle in front of you to stop."); return; }
            if (!mine.IsSirenOn) { mine.IsSirenOn = true; mine.IsSirenSilent = true; }
            Start(best, false);
        }

        public static void Park(Ped driver)
        {
            if (driver == null || !driver.IsInAnyVehicle(false)) return;
            Vehicle v = driver.CurrentVehicle;
            Vector3 side = v.GetOffsetPosition(new Vector3(3.2f, 20f, 0f));
            Nat.Run(Hash.TASK_VEHICLE_PARK, driver.H, v.H, side.X, side.Y, side.Z, v.Heading, 0, 20f, true);
        }

        public static void Tick() { if (Current != null) { try { Current.Tick(); } catch (Exception e) { Log.Error("pullover", e); Current.End(false); } } }
    }
}
