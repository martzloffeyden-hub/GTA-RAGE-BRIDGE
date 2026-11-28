// Backup units (Functions.RequestBackup and the B menu): patrol, state, SWAT, NOOSE, air, EMS, fire, prisoner
// transport. Units spawn out of sight on a road, drive in (code 2/3), help on scene, then leave on their own.
using System;
using System.Collections.Generic;
using System.Linq;
using GTA.Native;
using LSPD_First_Response;
using LSPD_First_Response.Engine.Scripting;
using Rage;

namespace RageBridge
{
    public static class Backup
    {
        sealed class Unit
        {
            public Vehicle Vehicle; public List<Ped> Crew = new List<Ped>(); public EBackupUnitType Type; public EBackupResponseType Response;
            public Vector3 Target; public DateTime Spawned = DateTime.UtcNow, Arrived = DateTime.MaxValue; public bool OnScene, Leaving; public Ped Prisoner; public Blip Blip;
        }
        static readonly List<Unit> units = new List<Unit>();
        static DateTime nextTick;
        public static int Count { get { return units.Count; } }

        struct Kit { public string[] Cars, Peds; public string Weapon; public int Crew; public bool Air; }
        static Kit KitFor(EBackupUnitType t, EWorldZoneCounty county)
        {
            bool city = county == EWorldZoneCounty.LosSantos;
            switch (t)
            {
                case EBackupUnitType.StateUnit: return new Kit { Cars = new[] { "police4", "policeb" }, Peds = new[] { "s_m_y_hwaycop_01" }, Weapon = "WEAPON_PISTOL", Crew = 1 };
                case EBackupUnitType.SwatTeam: return new Kit { Cars = new[] { "riot" }, Peds = new[] { "s_m_y_swat_01" }, Weapon = "WEAPON_CARBINERIFLE", Crew = 4 };
                case EBackupUnitType.NooseTeam: return new Kit { Cars = new[] { "fbi2", "riot" }, Peds = new[] { "s_m_y_swat_01" }, Weapon = "WEAPON_CARBINERIFLE", Crew = 4 };
                case EBackupUnitType.AirUnit: return new Kit { Cars = new[] { "polmav" }, Peds = new[] { city ? "s_m_y_cop_01" : "s_m_y_sheriff_01" }, Weapon = "WEAPON_PISTOL", Crew = 2, Air = true };
                case EBackupUnitType.NooseAirUnit: return new Kit { Cars = new[] { "annihilator", "polmav" }, Peds = new[] { "s_m_y_swat_01" }, Weapon = "WEAPON_CARBINERIFLE", Crew = 2, Air = true };
                case EBackupUnitType.Ambulance: return new Kit { Cars = new[] { "ambulance" }, Peds = new[] { "s_m_m_paramedic_01" }, Weapon = null, Crew = 2 };
                case EBackupUnitType.Firetruck: return new Kit { Cars = new[] { "firetruk" }, Peds = new[] { "s_m_y_fireman_01" }, Weapon = "WEAPON_FIREEXTINGUISHER", Crew = 3 };
                case EBackupUnitType.PrisonerTransport: return new Kit { Cars = new[] { "policet" }, Peds = new[] { city ? "s_m_y_cop_01" : "s_m_y_sheriff_01" }, Weapon = "WEAPON_PISTOL", Crew = 2 };
                default:
                    return city ? new Kit { Cars = new[] { "police", "police2", "police3" }, Peds = new[] { "s_m_y_cop_01", "s_f_y_cop_01" }, Weapon = "WEAPON_PISTOL", Crew = 2 }
                                : new Kit { Cars = new[] { "sheriff", "sheriff2" }, Peds = new[] { "s_m_y_sheriff_01", "s_f_y_sheriff_01" }, Weapon = "WEAPON_PISTOL", Crew = 2 };
            }
        }

        public static Vehicle Request(Vector3 pos, EBackupResponseType resp, EBackupUnitType type, string agency, bool exact, bool noTask, int? occupants)
        {
            try
            {
                if (units.Count >= 8) { Game.DisplayNotification("~o~Dispatch~s~: all units are already committed."); return null; }
                Kit kit = KitFor(type, Zones.At(pos).County);
                Vector3 spawn = exact ? pos : SpawnPoint(pos);
                if (kit.Air) spawn = new Vector3(spawn.X, spawn.Y, spawn.Z + 90f);
                float heading = MathHelper.ConvertDirectionToHeading(pos - spawn);
                var v = new Vehicle(new Model(Rng.Pick(kit.Cars)), spawn, heading);
                if (!v.IsValid()) return null;
                var u = new Unit { Vehicle = v, Type = type, Response = resp, Target = pos };
                int crew = Math.Max(1, Math.Min(occupants ?? kit.Crew, v.PassengerCapacity + 1));
                for (int i = 0; i < crew; i++)
                {
                    var p = new Ped(new Model(Rng.Pick(kit.Peds)), spawn, heading);
                    if (!p.IsValid()) continue;
                    p.WarpIntoVehicle(v, i - 1);
                    if (type != EBackupUnitType.Ambulance && type != EBackupUnitType.Firetruck) PoliceState.MakeCop(p);
                    else Nat.Run(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, p.H, Nat.Joaat(type == EBackupUnitType.Ambulance ? "MEDIC" : "FIREMAN"));
                    if (kit.Weapon != null) p.Inventory.GiveNewWeapon(kit.Weapon, 300, false);
                    if (type == EBackupUnitType.SwatTeam || type == EBackupUnitType.NooseTeam) { p.Armor = 100; p.Accuracy = 45; }
                    p.BlockPermanentEvents = false;
                    Nat.Run(Hash.SET_PED_COMBAT_ATTRIBUTES, p.H, 46, true);
                    u.Crew.Add(p);
                }
                if (u.Crew.Count == 0) { Release(u); return null; } // no crew could spawn: do not track an empty unit
                bool code3 = resp != EBackupResponseType.Code2;
                v.IsSirenOn = code3 || type == EBackupUnitType.Ambulance || type == EBackupUnitType.Firetruck;
                u.Blip = new Blip(v) { Color = System.Drawing.Color.FromArgb(93, 182, 229), Scale = 0.6f, Name = "Renfort" };
                Ped driver = v.Driver;
                if (driver != null && !noTask)
                {
                    if (kit.Air) Nat.Run(Hash.TASK_HELI_MISSION, driver.H, v.H, 0, 0, pos.X, pos.Y, pos.Z + 35f, 4, 40f, 15f, -1f, 35, 30, -1f, 0);
                    else Nat.Run(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE, driver.H, v.H, pos.X, pos.Y, pos.Z, code3 ? 32f : 17f, code3 ? 787004 : 786603, 18f);
                    driver.KeepTasks = true;
                }
                units.Add(u);
                LSPD_First_Response.Mod.API.Events.BackupCreated(v, pos, resp, type, agency ?? Agencies.LocalAgency(pos));
                Scanner.Play(code3 ? "UNITS_RESPOND_CODE_03" : "UNITS_RESPOND_CODE_02", null);
                return v;
            }
            catch (Exception e) { Log.Error("RequestBackup", e); return null; }
        }

        // Out of sight on a road 160-260 m away, never closer than 110 m to the player.
        static Vector3 SpawnPoint(Vector3 pos)
        {
            Vector3 player = Entities.Player.Position;
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = World.GetNextPositionOnStreet(pos.Around(160f, 260f));
                if (p.DistanceTo(player) > 110f) return p;
            }
            return World.GetNextPositionOnStreet(pos.Around(220f));
        }

        public static void RequestTransport(Ped suspect)
        {
            if (suspect == null || !suspect.IsValid()) return;
            if (!suspect.IsCuffed) Interaction.Arrest(suspect, true);
            Vehicle v = Request(suspect.Position, EBackupResponseType.Code2, EBackupUnitType.PrisonerTransport, null, false, false, 2);
            var u = units.LastOrDefault(x => x.Vehicle == v);
            if (u != null) { u.Prisoner = suspect; Game.DisplayNotification("~b~Dispatch~s~: transport van on its way for " + PoliceState.PersonaOf(suspect).FullName + "."); }
        }

        public static void DismissAll()
        {
            foreach (var u in units.ToList()) Leave(u);
            if (units.Count > 0) Game.DisplayNotification("~b~Dispatch~s~: backup released.");
        }

        // 2 Hz unit brain.
        public static void Tick()
        {
            if (DateTime.UtcNow < nextTick || units.Count == 0) return;
            nextTick = DateTime.UtcNow.AddMilliseconds(500);
            foreach (var u in units.ToList())
            {
                try { Step(u); }
                catch (Exception e) { Log.Error("backup unit", e); Release(u); }
            }
        }

        static void Step(Unit u)
        {
            if (!u.Vehicle.IsValid() || u.Crew.All(p => !p.IsValid() || p.IsDead)) { Release(u); return; }
            if (u.Leaving)
            {
                if (u.Vehicle.DistanceTo(Entities.Player) > 200f || (DateTime.UtcNow - u.Spawned).TotalSeconds > Config.BackupLifetimeSeconds + 90) Release(u);
                return;
            }
            if ((DateTime.UtcNow - u.Spawned).TotalSeconds > Config.BackupLifetimeSeconds) { Leave(u); return; }
            if (!u.OnScene)
            {
                bool air = u.Type == EBackupUnitType.AirUnit || u.Type == EBackupUnitType.NooseAirUnit;
                if (u.Vehicle.DistanceTo2D(u.Target) < (air ? 40f : 28f) || (DateTime.UtcNow - u.Spawned).TotalSeconds > 100) Arrive(u, air);
                return;
            }
            if (u.Type == EBackupUnitType.PrisonerTransport && u.Prisoner != null && u.Prisoner.IsValid())
            {
                if (u.Prisoner.IsInVehicle(u.Vehicle, false))
                {
                    Ped pr = u.Prisoner;
                    Game.DisplayNotification("~b~Transport~s~: suspect taken in charge.");
                    PoliceState.Record("Transferred by van: " + PoliceState.PersonaOf(pr).FullName);
                    foreach (var set in new[] { PoliceState.Arrested, PoliceState.InCustody, PoliceState.Cuffed, PoliceState.Escorted }) set.Remove(pr.H);
                    u.Crew.Add(pr); // leaves and is released with the van
                    u.Prisoner = null;
                    Leave(u);
                }
                else if (u.Prisoner.DistanceTo(u.Vehicle) < 6f) u.Prisoner.WarpIntoVehicle(u.Vehicle, u.Vehicle.IsSeatFree(1) ? 1 : 2);
                return;
            }
            Pursuit pu = PursuitEngine.Active;
            if (pu != null && u.Type != EBackupUnitType.Ambulance && u.Type != EBackupUnitType.Firetruck)
                foreach (Ped c in u.Crew) if (c.IsValid() && c.IsAlive && !pu.Cops.Contains(c)) pu.AddCop(c);
        }

        static void Arrive(Unit u, bool air)
        {
            u.OnScene = true; u.Arrived = DateTime.UtcNow;
            if (u.Vehicle.IsSirenOn && u.Type != EBackupUnitType.Firetruck) u.Vehicle.IsSirenSilent = true;
            if (air) return; // the helicopter circles via its heli mission
            Vector3 t = u.Target;
            foreach (Ped c in u.Crew)
            {
                if (!c.IsValid()) continue;
                if (u.Type == EBackupUnitType.PrisonerTransport && c == u.Vehicle.Driver) continue;
                Nat.Run(Hash.TASK_LEAVE_VEHICLE, c.H, u.Vehicle.H, 256);
            }
            if (u.Type == EBackupUnitType.Ambulance) TreatInjured(u);
            else if (u.Type == EBackupUnitType.Firetruck) FightFire(u);
            else if (u.Type == EBackupUnitType.PrisonerTransport && u.Prisoner != null && u.Prisoner.IsValid())
            {
                Ped officer = u.Crew.FirstOrDefault(c => c.IsValid() && c != u.Vehicle.Driver);
                if (officer != null) Nat.Run(Hash.TASK_GO_TO_ENTITY, officer.H, u.Prisoner.H, -1, 1.5f, 1.5f, 1073741824, 0);
                Nat.Run(Hash.TASK_ENTER_VEHICLE, u.Prisoner.H, u.Vehicle.H, 20000, u.Vehicle.IsSeatFree(1) ? 1 : 2, 1f, 1, 0);
            }
            else
                foreach (Ped c in u.Crew) if (c.IsValid()) Nat.Run(Hash.TASK_COMBAT_HATED_TARGETS_AROUND_PED, c.H, 40f, 0);
        }

        static void TreatInjured(Unit u)
        {
            var victims = GTA.World.GetNearbyPeds(Nat.V(u.Target), 40f).Select(g => Entities.Ped(g.Handle))
                .Where(p => p != null && !p.IsPlayer && p.IsHuman && (p.IsDead || p.Health < 140)).Take(2).ToList();
            int i = 0;
            foreach (Ped medic in u.Crew.Where(c => c.IsValid()))
            {
                if (i >= victims.Count) break;
                Ped v = victims[i++]; var m = medic;
                GameFiber.StartNew(() =>
                {
                    Nat.Run(Hash.TASK_GO_TO_ENTITY, m.H, v.H, -1, 1.2f, 2f, 1073741824, 0);
                    GameFiber.WaitUntil(() => !m.IsValid() || !v.IsValid() || m.DistanceTo(v) < 2f, 25000);
                    if (!m.IsValid() || !v.IsValid()) return;
                    Nat.Run(Hash.TASK_START_SCENARIO_IN_PLACE, m.H, "CODE_HUMAN_MEDIC_TEND_TO_DEAD", 0, true);
                    GameFiber.Sleep(9000);
                    if (!v.IsValid()) return;
                    if (v.IsDead && Rng.Chance(0.45)) { v.Resurrect(); v.Health = 170; Game.DisplayNotification("~g~EMS~s~: the victim was revived."); }
                    else if (v.IsDead) Game.DisplayNotification("~o~EMS~s~: death pronounced on the scene.");
                    else { v.Health = 200; Game.DisplayNotification("~g~EMS~s~: victim treated."); }
                    Nat.Run(Hash.CLEAR_PED_TASKS, m.H);
                }, "ems");
            }
        }

        static void FightFire(Unit u)
        {
            var t = u.Target;
            foreach (Ped f in u.Crew.Where(c => c.IsValid()))
            {
                var ff = f;
                GameFiber.StartNew(() =>
                {
                    GameFiber.Sleep(2500);
                    if (!ff.IsValid()) return;
                    Nat.Run(Hash.SET_CURRENT_PED_WEAPON, ff.H, Nat.Joaat("WEAPON_FIREEXTINGUISHER"), true);
                    Nat.Run(Hash.TASK_SHOOT_AT_COORD, ff.H, t.X, t.Y, t.Z, 12000, Nat.Joaat("FIRING_PATTERN_FULL_AUTO"));
                    GameFiber.Sleep(12000);
                    Nat.Run(Hash.STOP_FIRE_IN_RANGE, t.X, t.Y, t.Z, 35f);
                    if (ff.IsValid()) Nat.Run(Hash.CLEAR_PED_TASKS, ff.H);
                }, "fire");
            }
            Game.DisplayNotification("~r~Firefighters~s~ on scene, extinguishing.");
        }

        static void Leave(Unit u)
        {
            if (u.Leaving) return;
            u.Leaving = true;
            if (u.Blip != null) u.Blip.Delete();
            if (!u.Vehicle.IsValid()) return;
            u.Vehicle.IsSirenOn = false;
            if (u.Crew.Count == 0) return;
            foreach (Ped c in u.Crew.Where(c => c.IsValid() && c.IsAlive))
            {
                PoliceState.Mark(PoliceState.BusyCops, c, false);
                int seat = c == u.Crew[0] ? -1 : u.Crew.IndexOf(c) - 1;
                if (!c.IsInVehicle(u.Vehicle, false)) Nat.Run(Hash.TASK_ENTER_VEHICLE, c.H, u.Vehicle.H, 20000, seat, 1f, 1, 0);
            }
            Ped d = u.Crew[0];
            if (d.IsValid()) GameFiber.StartNew(() =>
            {
                GameFiber.WaitUntil(() => !d.IsValid() || u.Crew.All(c => !c.IsValid() || c.IsDead || c.IsInVehicle(u.Vehicle, false)), 20000);
                if (d.IsValid() && u.Vehicle.IsValid() && d.IsInVehicle(u.Vehicle, false)) Nat.Run(Hash.TASK_VEHICLE_DRIVE_WANDER, d.H, u.Vehicle.H, 17f, 786603);
            }, "backup leave");
        }

        static void Release(Unit u)
        {
            units.Remove(u);
            if (u.Blip != null) u.Blip.Delete();
            foreach (Ped c in u.Crew) if (c.IsValid()) { PoliceState.Mark(PoliceState.BusyCops, c, false); c.Dismiss(); }
            if (u.Vehicle.IsValid()) u.Vehicle.Dismiss();
        }

        public static void ReleaseAll() { foreach (var u in units.ToList()) Release(u); }
    }
}
