// Rage Bridge V - the SHVDN entry script. Stays asleep when the real RAGE Plugin Hook is running (no double
// LSPDFR); otherwise loads the LSPDFR plugins and drives the patrol engine, keys and HUD every frame.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using GTA.Native;
using LSPD_First_Response;
using Rage;

namespace RageBridge
{
    public sealed class Host : GTA.Script
    {
        public static bool Active;
        bool started, sleeping;
        DateTime nextPrune = DateTime.UtcNow, nextSlow = DateTime.UtcNow;
        readonly List<Blip> stationBlips = new List<Blip>();
        int savedMaxWanted = 5;

        public Host()
        {
            Interval = 0;
            Tick += OnTick;
            Aborted += OnAborted;
        }

        static bool RealRphRunning()
        {
            try
            {
                foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                    if (m.ModuleName.IndexOf("RagePluginHook", StringComparison.OrdinalIgnoreCase) >= 0 || m.ModuleName.IndexOf("RAGEPluginHook", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                return Process.GetProcessesByName("RAGEPluginHook").Length > 0;
            }
            catch { return false; }
        }

        void Start()
        {
            started = true;
            if (RealRphRunning())
            {
                sleeping = true;
                Log.Write("RAGE Plugin Hook detected: Rage Bridge stays asleep (real LSPDFR handles plugins).");
                Game.DisplayNotification("~b~Rage Bridge V~s~ asleep: RAGE Plugin Hook is active.");
                return;
            }
            Fibers.MarkScriptThread();
            Log.Write("Rage Bridge V starting - game folder " + Paths.Game);
            // RPH plugins open data files relative to the game folder (e.g. Plugins\LSPDFR\686Callouts\...).
            try { if (!string.Equals(Environment.CurrentDirectory.TrimEnd('\\'), Paths.Game.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) Environment.CurrentDirectory = Paths.Game; } catch (Exception ex) { Log.Error("cwd", ex); }
            Config.Load();
            Ui.Blur = Config.ScreenBlur;
            Data.LoadAsync();
            Scanner.Init();
            AppDomain.CurrentDomain.SetData("RageBridge.OnDuty", false);
            Active = true;
            PluginManager.LoadAll();
            int plugins = PluginManager.All.Count(p => !p.IsLibrary && !p.Disabled);
            Game.DisplayNotification("~b~Rage Bridge V~s~ ready: " + plugins + " LSPDFR plugin(s) loaded.~n~~c~Ctrl+Alt+" + Config.DutyKey + "~s~: go on duty.");
        }

        void OnTick(object sender, EventArgs e)
        {
            Fibers.MarkScriptThread();
            if (!started)
            {
                if (Nat.Call<bool>(Hash.GET_IS_LOADING_SCREEN_ACTIVE)) return;
                // a startup failure must be logged, not abort the script for the whole session
                try { Start(); }
                catch (Exception ex) { Log.Error("startup", ex); Active = true; }
            }
            if (sleeping) return;
            try
            {
                Input.Sample(Nat.Call<int>(Hash.GET_FRAME_COUNT));
                Scanner.Paused = Nat.Call<bool>(Hash.IS_PAUSE_MENU_ACTIVE);
                Fibers.EnsureHosts();
                Game.RaiseFrame();
                HandleKeys();
                if (PoliceState.OnDuty)
                {
                    DutyFrame();
                    CalloutEngine.Tick();
                    PursuitEngine.Tick();
                    PulloverEngine.Tick();
                    Interaction.Tick();
                    Backup.Tick();
                }
                Ui.Draw();
                if (DateTime.UtcNow > nextPrune) { nextPrune = DateTime.UtcNow.AddSeconds(5); Entities.Prune(); PoliceState.Prune(); }
            }
            catch (Exception ex) { Log.Error("host tick", ex); }
        }

        static bool Mods(bool ctrl, bool alt, bool shift)
        {
            return Input.RawDown(0x11) == ctrl && Input.RawDown(0x12) == alt && (!shift || Input.RawDown(0x10));
        }

        void HandleKeys()
        {
            if (Input.JustPressed(Config.DutyKey) && Mods(true, true, false)) { HubMenu(); return; }
            if (Ui.MenuOpen || Mdt.IsOpen) return; // they read their own keys
            if (StationPrompt()) return;
            if (!PoliceState.OnDuty || Input.RawDown(0x11) || Input.RawDown(0x12)) return;
            if (Input.JustPressed(Config.ComputerKey)) { Mdt.Toggle(); return; }
            if (Input.JustPressed(Config.BackupKey) && !Input.RawDown(0x10)) { BackupMenu(); return; }
            if (Input.JustPressed(Config.TrafficStopKey) && Entities.Player.IsInAnyVehicle(false)) { GameFiber.StartNew(PulloverEngine.TryFromPlayer, "pullover start"); return; }
            if (Input.JustPressed(Config.InteractKey)) GameFiber.StartNew(Interaction.OnInteractKey, "interact");
        }

        // LSPDFR-style: walk up to a police station entrance and press E to go on / off duty.
        bool StationPrompt()
        {
            if (!Data.Ready) return false;
            Ped p = Entities.Player;
            if (!p.IsOnFoot) return false;
            Station st = Data.NearestStation(p.Position);
            if (st == null || p.DistanceTo(st.Position) > 3.5f) return false;
            Game.DisplayHelp("~INPUT_CONTEXT~ " + (PoliceState.OnDuty ? "End duty" : "Go on duty") + " - " + st.Name, 200);
            if (Input.JustPressed(Config.InteractKey) && DateTime.UtcNow > nextSlow)
            {
                nextSlow = DateTime.UtcNow.AddSeconds(1);
                bool on = !PoliceState.OnDuty;
                GameFiber.StartNew(() => SetDuty(on), "duty"); // plugin duty handlers may sleep: never on the host tick
                return true;
            }
            return false;
        }

        void HubMenu()
        {
            var items = new List<Ui.Item>();
            items.Add(new Ui.Item(PoliceState.OnDuty ? "End duty" : "Go on duty", "Enables calls, stops and backup", () => SetDuty(!PoliceState.OnDuty)));
            if (PoliceState.OnDuty)
            {
                items.Add(new Ui.Item("Patrol vehicle", "Brings a patrol car next to you", SpawnPatrolCar));
                items.Add(new Ui.Item("Duty equipment", "Pistol, taser, baton, flashlight, vest", Loadout));
                items.Add(new Ui.Item(PoliceState.AvailableForCalls ? "Go unavailable" : "Go available", "Receive calls or not", () => PoliceState.AvailableForCalls = !PoliceState.AvailableForCalls));
                items.Add(new Ui.Item("Start a call...", CalloutEngine.Registered.Count(c => !c.Disabled) + " calls available", CalloutMenu));
                items.Add(new Ui.Item("Onboard computer", Config.ComputerKey.ToString(), Mdt.Toggle));
                items.Add(new Ui.Item("End the current call", Config.EndCalloutKey.ToString(), CalloutEngine.StopCurrent));
            }
            items.Add(new Ui.Item("Bridge status", PluginManager.All.Count + " plugins detected - see the System tab", () => { if (!Mdt.IsOpen) Mdt.Toggle(); }));
            Ui.OpenMenu("Rage Bridge V", PoliceState.OnDuty ? "On duty" : "Off duty", items);
        }

        void CalloutMenu()
        {
            var items = CalloutEngine.Registered.Where(c => !c.Disabled).OrderBy(c => c.Plugin).ThenBy(c => c.Name)
                .Select(c => new Ui.Item(c.Name, c.Plugin + " - " + c.Probability, () => CalloutEngine.ForceStart(c.Name))).ToList();
            if (items.Count == 0) { Game.DisplayNotification("No call registered by the plugins."); return; }
            Ui.OpenMenu("Start a call", items.Count + " calls", items);
        }

        void BackupMenu()
        {
            Vector3 pos = Entities.Player.Position;
            Ped cuffed = PoliceState.Arrested.Select(Entities.Ped).FirstOrDefault(x => x != null && x.IsValid() && x.DistanceTo(Entities.Player) < 30f && !x.IsInAnyVehicle(false));
            var items = new List<Ui.Item>
            {
                new Ui.Item("Patrol - code 2", "No lights, normal speed", () => Backup.Request(pos, EBackupResponseType.Code2, EBackupUnitType.LocalUnit, null, false, false, null)),
                new Ui.Item("Patrol - code 3", "Emergency, siren", () => Backup.Request(pos, EBackupResponseType.Code3, EBackupUnitType.LocalUnit, null, false, false, null)),
                new Ui.Item("State Police (SAHP)", "Highway unit", () => Backup.Request(pos, EBackupResponseType.Code3, EBackupUnitType.StateUnit, null, false, false, null)),
                new Ui.Item("SWAT", "Heavy response team", () => Backup.Request(pos, EBackupResponseType.Code3, EBackupUnitType.SwatTeam, null, false, false, null)),
                new Ui.Item("NOOSE", "Federal unit", () => Backup.Request(pos, EBackupResponseType.Code3, EBackupUnitType.NooseTeam, null, false, false, null)),
                new Ui.Item("Helicoptere", "Air support", () => Backup.Request(pos, EBackupResponseType.Code3, EBackupUnitType.AirUnit, null, false, false, null)),
                new Ui.Item("Ambulance", "Medical care", () => Backup.Request(pos, EBackupResponseType.Code3, EBackupUnitType.Ambulance, null, false, false, null)),
                new Ui.Item("Pompiers", "Fire nearby", () => Backup.Request(pos, EBackupResponseType.Code3, EBackupUnitType.Firetruck, null, false, false, null)),
                new Ui.Item("Transport van", cuffed != null ? "For " + PoliceState.PersonaOf(cuffed).FullName : "No cuffed suspect nearby", () => { if (cuffed != null) Backup.RequestTransport(cuffed); }),
                new Ui.Item("Dismiss backup", Backup.Count + " unit(s) committed", Backup.DismissAll),
            };
            Ui.OpenMenu("Renforts", Zones.At(pos).RealAreaName, items);
        }

        int savedRelPlayerCop = 3, savedRelCopPlayer = 3;
        void SetDuty(bool on) { SetDuty(on, true); }
        void SetDuty(bool on, bool notifyPlugins)
        {
            if (PoliceState.OnDuty == on) return;
            int player = Nat.Call<int>(Hash.PLAYER_ID);
            uint playerGroup = Nat.Joaat("PLAYER"), cop = Nat.Joaat("COP");
            if (on)
            {
                PoliceState.OnDuty = true;
                savedMaxWanted = Nat.Call<int>(Hash.GET_MAX_WANTED_LEVEL);
                savedRelPlayerCop = Nat.Call<int>(Hash.GET_RELATIONSHIP_BETWEEN_GROUPS, playerGroup, cop);
                savedRelCopPlayer = Nat.Call<int>(Hash.GET_RELATIONSHIP_BETWEEN_GROUPS, cop, playerGroup);
                Nat.Run(Hash.SET_PLAYER_WANTED_LEVEL, player, 0, false);
                Nat.Run(Hash.SET_PLAYER_WANTED_LEVEL_NOW, player, false);
                Nat.Run(Hash.SET_MAX_WANTED_LEVEL, 0);
                Nat.Run(Hash.SET_RELATIONSHIP_BETWEEN_GROUPS, 0, playerGroup, cop);
                Nat.Run(Hash.SET_RELATIONSHIP_BETWEEN_GROUPS, 0, cop, playerGroup);
                if (Config.GiveLoadout) Loadout();
                if (Config.StationBlips) foreach (Station s in Data.Stations) stationBlips.Add(new Blip(s.Position) { Sprite = BlipSprite.PoliceStation, Scale = 0.8f, Name = s.Name });
                AppDomain.CurrentDomain.SetData("RageBridge.OnDuty", true);
                CalloutEngine.ScheduleNext();
                Scanner.Play("ATTENTION_ALL_UNITS REPORT_RESPONSE_COPY", null);
                Ui.ShowCard("On duty", Zones.At(Entities.Player.Position).RealAreaName, new List<string> {
                    Config.AcceptKey + " accept a call   -   " + Config.EndCalloutKey + " end it",
                    Config.InteractKey + " arrest / interact on foot",
                    Config.TrafficStopKey + " traffic stop (police vehicle)",
                    Config.BackupKey + " backup   -   " + Config.ComputerKey + " onboard computer" }, Ui.Accent);
                PluginManager.RaiseDuty(true);
                Log.Write("On duty: " + CalloutEngine.Registered.Count + " callouts registered");
            }
            else
            {
                // each step isolated: one failure must not leave the player half on duty (wanted level, cops)
                Step("callout", CalloutEngine.StopCurrent);
                Step("pullover", () => { if (PulloverEngine.Current != null) PulloverEngine.Current.End(false); });
                Step("pursuits", PursuitEngine.EndAll);
                Step("backup", Backup.DismissAll);
                Step("blips", () => { foreach (Blip b in stationBlips) b.Delete(); stationBlips.Clear(); });
                Step("wanted", () => Nat.Run(Hash.SET_MAX_WANTED_LEVEL, Math.Max(1, savedMaxWanted)));
                Step("relations", () =>
                {
                    Nat.Run(Hash.SET_RELATIONSHIP_BETWEEN_GROUPS, savedRelPlayerCop, playerGroup, cop);
                    Nat.Run(Hash.SET_RELATIONSHIP_BETWEEN_GROUPS, savedRelCopPlayer, cop, playerGroup);
                });
                Step("shield", () => Safety.Shield(false));
                PoliceState.ClearSuspects();
                PoliceState.OnDuty = false;
                AppDomain.CurrentDomain.SetData("RageBridge.OnDuty", false);
                Step("ui", () => { if (Mdt.IsOpen) Mdt.Toggle(); Ui.CloseMenus(); });
                if (notifyPlugins) PluginManager.RaiseDuty(false);
                Game.DisplayNotification("~b~End of duty.~s~ Arrests: " + PoliceState.Arrests + "  -  Calls: " + PoliceState.CalloutsDone);
            }
        }

        static void Step(string what, Action a)
        {
            try { a(); } catch (Exception e) { Log.Error("off duty " + what, e); }
        }

        // Cops stay friendly and the wanted level stays at zero while on duty (as LSPDFR does).
        void DutyFrame()
        {
            int player = Nat.Call<int>(Hash.PLAYER_ID);
            if (Nat.Call<int>(Hash.GET_PLAYER_WANTED_LEVEL, player) > 0) { Nat.Run(Hash.SET_PLAYER_WANTED_LEVEL, player, 0, false); Nat.Run(Hash.SET_PLAYER_WANTED_LEVEL_NOW, player, false); }
        }

        static void Loadout()
        {
            Ped p = Entities.Player;
            foreach (string w in new[] { "WEAPON_COMBATPISTOL", "WEAPON_STUNGUN", "WEAPON_NIGHTSTICK", "WEAPON_FLASHLIGHT" })
                if (!Nat.Call<bool>(Hash.HAS_PED_GOT_WEAPON, p.H, Nat.Joaat(w), false)) Nat.Run(Hash.GIVE_WEAPON_TO_PED, p.H, Nat.Joaat(w), 120, false, false);
            if (p.Armor < 100) p.Armor = 100;
        }

        static void SpawnPatrolCar()
        {
            Ped p = Entities.Player;
            bool city = Zones.At(p.Position).County == LSPD_First_Response.Engine.Scripting.EWorldZoneCounty.LosSantos;
            string[] cars = city ? new[] { "police", "police2", "police3" } : new[] { "sheriff", "sheriff2" };
            Vector3 spot = World.GetNextPositionOnStreet(p.GetOffsetPositionFront(8f));
            if (spot.DistanceTo(p.Position) > 40f) spot = p.GetOffsetPosition(new Vector3(4f, 4f, 0f));
            var v = new Vehicle(new Model(Rng.Pick(cars)), spot, p.Heading);
            if (!v.IsValid()) { Game.DisplayNotification("~o~Vehicle unavailable.~s~"); return; }
            Nat.Run(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, v.H, 5f);
            v.IsPersistent = false; // ambient once the player leaves it, like a normal car
            Entities.Released(v.H);
            Nat.Run(Hash.SET_VEHICLE_HAS_BEEN_OWNED_BY_PLAYER, v.H, true);
            Game.DisplayNotification("~b~Patrol vehicle~s~ ready next to you.");
        }

        void OnAborted(object sender, EventArgs e)
        {
            if (!Active) return;
            Fibers.MarkScriptThread(); // SHVDN raises Aborted on a thread that may call natives (script or main)
            Log.Write("Rage Bridge V shutting down");
            // plugins get Finally() below; their duty handlers may sleep, which the abort thread cannot do
            try { if (PoliceState.OnDuty) SetDuty(false, false); } catch (Exception ex) { Log.Error("shutdown duty", ex); }
            try { PluginManager.Shutdown(); } catch (Exception ex) { Log.Error("shutdown plugins", ex); }
            Fibers.AbortAll();
            try { Backup.ReleaseAll(); BlipRegistry.RemoveAll(); Entities.ReleaseAll(); } catch (Exception ex) { Log.Error("shutdown cleanup", ex); }
            if (Mdt.IsOpen) Nat.Run(Hash.TRIGGER_SCREENBLUR_FADE_OUT, 0f);
            Active = false;
        }
    }
}
