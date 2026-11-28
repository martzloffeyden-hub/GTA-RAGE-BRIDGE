// On-foot policing: stop a ped, ID, questions (StopThePed lines), frisk, cuff/arrest, escort, place in a car,
// book at a station, citations (CompuLite list), and the traffic stop conversation.
using System;
using System.Collections.Generic;
using System.Linq;
using GTA.Native;
using LSPD_First_Response.Engine.Scripting.Entities;
using LSPD_First_Response.Mod.API;
using Rage;

namespace RageBridge
{
    public static class Interaction
    {
        static DateTime nextHint;

        public static Ped FindTarget()
        {
            Ped player = Entities.Player;
            var o = new OutputArgument();
            if (Nat.Call<bool>(Hash.GET_ENTITY_PLAYER_IS_FREE_AIMING_AT, Nat.Call<int>(Hash.PLAYER_ID), o))
            {
                Ped aimed = Entities.Ped(o.GetResult<int>());
                if (aimed != null && aimed.IsAlive && aimed.DistanceTo(player) < 20f) return aimed;
            }
            Ped best = null; float bd = 3.5f;
            Vector3 fwd = player.ForwardVector, me = player.Position;
            foreach (GTA.Ped gp in GTA.World.GetNearbyPeds(Nat.V(me), 4f))
            {
                if (gp.Handle == player.H) continue;
                Ped p = Entities.Ped(gp.Handle);
                if (p == null || !p.IsAlive || !p.IsHuman) continue;
                Vector3 to = p.Position - me; float d = to.Length();
                if (d < bd && (d < 1.2f || Vector3.Dot(Vector3.Normalize(to), fwd) > 0.3f)) { bd = d; best = p; }
            }
            return best;
        }

        public static void OnInteractKey()
        {
            Ped player = Entities.Player;
            Pullover pull = PulloverEngine.Current;
            if (pull != null && player.IsOnFoot && player.DistanceTo(pull.Vehicle) < 4.5f && pull.Driver.IsValid() && !PoliceState.Has(PoliceState.Arrested, pull.Driver))
            { PulloverMenu(pull); return; }
            if (!player.IsOnFoot) return;
            if (TryCuffSurrendered()) return;
            Ped t = FindTarget();
            // booking only when nobody is targeted, so the custody menu still works near a station
            if (t == null) { TryBook(); return; }
            if (PoliceState.IsCop(t)) { Game.DisplaySubtitle("~b~Partner:~s~ All quiet on my side.", 2500); return; }
            if (PoliceState.Has(PoliceState.Arrested, t) || t.IsCuffed) { CustodyMenu(t); return; }
            if (!PoliceState.Has(PoliceState.Stopped, t) && !PoliceState.Has(PoliceState.Surrendered, t)) { Stop(t); return; }
            PedMenu(t);
        }

        public static void Stop(Ped p)
        {
            if (p.IsInAnyVehicle(false)) { Game.DisplayHelp("For a driver, make a ~b~traffic stop~s~ (" + Config.TrafficStopKey + ")."); return; }
            if (Rng.NextDouble() < PoliceState.ResistanceOf(p) * 0.6)
            {
                Game.DisplayNotification("~r~" + PoliceState.PersonaOf(p).FullName + " is running!");
                Pursuit pu = PursuitEngine.Create(); pu.AddSuspect(p); pu.SetActiveForPlayer(true);
                return;
            }
            PoliceState.Mark(PoliceState.Stopped, p, true);
            p.IsPersistent = true; p.BlockPermanentEvents = true;
            Nat.Run(Hash.CLEAR_PED_TASKS, p.H);
            Nat.Run(Hash.TASK_TURN_PED_TO_FACE_ENTITY, p.H, Entities.Player.H, 1500);
            Nat.Run(Hash.TASK_STAND_STILL, p.H, -1);
            p.KeepTasks = true;
            p.PlayAmbientSpeech("GENERIC_HI");
            LSPD_First_Response.Mod.API.Events.PedStopped(p);
            Game.DisplayHelp("Person detained. ~INPUT_CONTEXT~ (" + Config.InteractKey + "): options.", 4000);
        }

        static void PedMenu(Ped p)
        {
            Persona per = PoliceState.PersonaOf(p);
            var items = new List<Ui.Item>
            {
                new Ui.Item("Ask for ID", "ID card and record", () => ShowId(p)),
                new Ui.Item("Ask a question", "Conversation", () => AskQuestion(p, false)),
                new Ui.Item("Frisk", "Safety pat-down", () => Frisk(p)),
                new Ui.Item("Write a fine", "CompuLite list", () => CitationMenu(p, false)),
                new Ui.Item("Cuff / arrest", "Arrestation", () => Arrest(p, true)),
                new Ui.Item("Let go", "End of stop", () => Release(p, true)),
            };
            Ui.OpenMenu("Interpellation", per.FullName, items);
        }

        static void CustodyMenu(Ped p)
        {
            Persona per = PoliceState.PersonaOf(p);
            bool escorted = PoliceState.Has(PoliceState.Escorted, p);
            var items = new List<Ui.Item>
            {
                new Ui.Item(escorted ? "Release the suspect" : "Escorter", "The suspect follows you", () => ToggleEscort(p)),
                new Ui.Item("Place in vehicle", "Rear seat of the nearest vehicle", () => PlaceInVehicle(p)),
                new Ui.Item("Request a transport van", "A unit is coming to pick them up", () => Backup.RequestTransport(p)),
                new Ui.Item("Frisk", "Palpation", () => Frisk(p)),
                new Ui.Item("Identite", "Record", () => ShowId(p)),
                new Ui.Item("Remove cuffs and release", "End of custody", () => Release(p, true)),
            };
            Ui.OpenMenu("Custody", per.FullName, items);
        }

        static void PulloverMenu(Pullover pull)
        {
            Ped d = pull.Driver;
            Persona per = PoliceState.PersonaOf(d);
            var items = new List<Ui.Item>
            {
                new Ui.Item("License and papers", "Driver identity", () => { ShowId(d); LSPD_First_Response.Mod.API.Events.PedPresentedId(d, pull.Handle); }),
                new Ui.Item("Check the vehicle", "Plate, insurance, owner", () => ShowVehicleRecord(pull.Vehicle)),
                new Ui.Item("Ask a question", "Stop conversation", () => { LSPD_First_Response.Mod.API.Events.TalkingToPed(pull.Handle, d); AskQuestion(d, true); }),
                new Ui.Item("Order out of the vehicle", "The driver gets out", () => pull.AskToLeave()),
                new Ui.Item("Write a fine", "Traffic offences", () => CitationMenu(d, true)),
                new Ui.Item("Verbal warning", "No action", () => { Game.DisplaySubtitle("~b~Officer:~s~ Just a warning this time.", 3000); PoliceState.Record("Warning: " + per.FullName); }),
                new Ui.Item("Search the vehicle", "Contraband search", () => SearchVehicle(pull)),
                new Ui.Item("Arrest the driver", "Arrestation", () => { pull.AskToLeave(); GameFiber.StartNew(() => { GameFiber.WaitWhile(() => d.IsValid() && d.IsInAnyVehicle(false), 6000); Arrest(d, true); }); }),
                new Ui.Item("Let them drive on", "End of stop", () => pull.Release()),
            };
            Ui.OpenMenu("Traffic stop", per.FullName + " - " + pull.Vehicle.LicensePlate, items);
        }

        public static void ShowId(Ped p)
        {
            if (p == null || !p.IsValid()) return;
            Persona per = PoliceState.PersonaOf(p);
            PoliceState.Mark(PoliceState.Identified, p, true);
            LSPD_First_Response.Mod.API.Events.PedLookedUp(p, per);
            string lic = per.ELicenseState == ELicenseState.Valid ? "~g~Valide" : per.ELicenseState == ELicenseState.Expired ? "~y~Expire" : per.ELicenseState == ELicenseState.Suspended ? "~r~Suspendu" : "~r~Aucun";
            var lines = new List<string>
            {
                "Born " + per.Birthday.ToString("dd/MM/yyyy") + " (" + per.Age + " ans)",
                "License: " + lic + "~s~",
                "Stops: " + per.TimesStopped + "   Fines: " + per.Citations,
                per.Wanted ? "~r~WANTED~s~ - " + per.AdvisoryText : "~g~No warrant~s~",
            };
            Ui.ShowCard(per.FullName, per.Gender == LSPD_First_Response.Gender.Male ? "Homme" : "Femme", lines, per.Wanted ? Ui.Danger : Ui.Accent);
            if (per.Wanted) Scanner.Play("ATTENTION_ALL_UNITS", null);
        }

        public static void ShowVehicleRecord(Vehicle v)
        {
            if (v == null || !v.IsValid()) return;
            VehicleRecord r = PoliceState.RecordOf(v);
            LSPD_First_Response.Mod.API.Events.VehicleLookedUp(v);
            string make = Nat.Call<string>(Hash.GET_FILENAME_FOR_AUDIO_CONVERSATION, Nat.Call<string>(Hash.GET_DISPLAY_NAME_FROM_VEHICLE_MODEL, v.Model.Hash));
            var lines = new List<string>
            {
                "Modele : " + make + "  (" + Palette.ColorName(v.PrimaryColor) + ")",
                "Owner: " + r.Owner,
                "Registration: " + (r.Registered ? "~g~in order" : "~r~expiree") + "~s~   Insurance: " + (r.Insured ? "~g~oui" : "~r~non") + "~s~",
                r.Stolen ? "~r~VEHICLE REPORTED STOLEN~s~" : (r.Advisory.Length > 0 ? "~y~" + r.Advisory + "~s~" : "~g~No report~s~"),
            };
            Ui.ShowCard("Plate " + v.LicensePlate, "Vehicle records", lines, r.Stolen ? Ui.Danger : Ui.Accent);
        }

        static void AskQuestion(Ped p, bool traffic)
        {
            Persona per = PoliceState.PersonaOf(p);
            bool nervous = per.Wanted || PoliceState.ContrabandOf(p).Any(c => c.Type != ContrabandType.Misc);
            List<QA> pool = traffic ? Data.TrafficQuestions : (nervous ? Data.PedNervous : Data.PedCalm);
            if (pool.Count == 0) pool = Data.PedCalm.Count > 0 ? Data.PedCalm : Data.TrafficQuestions;
            if (pool.Count == 0) { Game.DisplaySubtitle("~b~Officer:~s~ Do you know why I pulled you over?~n~~y~" + per.Forename + " :~s~ No, officer.", 5000); return; }
            QA qa = Rng.Pick(pool);
            string q = qa.Question.Replace("___", "Los Santos");
            Game.DisplaySubtitle("~b~Officer:~s~ " + q + "~n~~y~" + per.Forename + " :~s~ " + Rng.Pick(qa.Answers), 7000);
            p.PlayAmbientSpeech(nervous ? "GENERIC_FRIGHTENED_MED" : "GENERIC_HOWS_IT_GOING");
        }

        public static void Frisk(Ped p)
        {
            PoliceState.Mark(PoliceState.Frisked, p, true);
            LSPD_First_Response.Mod.API.Events.PedFrisked(p, Entities.Player);
            var items = PoliceState.ContrabandOf(p);
            var shown = new List<string>();
            foreach (PedContraband c in items)
            {
                shown.Add((c.Type == ContrabandType.Weapon ? "~r~" : c.Type == ContrabandType.Narcotics ? "~o~" : "~s~") + c.Name + "~s~");
                if (c.Type != ContrabandType.Misc) LSPD_First_Response.Mod.API.Events.ContrabandFound(p, c);
            }
            if (items.Any(c => c.Type == ContrabandType.Weapon)) Nat.Run(Hash.REMOVE_ALL_PED_WEAPONS, p.H, true);
            Ui.ShowCard("Frisk", PoliceState.PersonaOf(p).FullName, shown.Count > 0 ? shown : new List<string> { "Nothing of note" }, items.Any(c => c.Type != ContrabandType.Misc) ? Ui.Danger : Ui.Accent);
        }

        static void SearchVehicle(Pullover pull)
        {
            var r = new Random(pull.Vehicle.H);
            Persona per = PoliceState.PersonaOf(pull.Driver);
            var found = new List<string>();
            if (r.Next(100) < (per.Wanted ? 45 : 10)) found.Add("~o~Narcotics under the seat~s~");
            if (r.Next(100) < (per.Wanted ? 30 : 4)) found.Add("~r~Weapon in the glove box~s~");
            if (r.Next(100) < 25) found.Add("Open bottle of alcohol");
            Ui.ShowCard("Vehicle search", pull.Vehicle.LicensePlate, found.Count > 0 ? found : new List<string> { "Nothing of note" }, found.Count > 0 ? Ui.Danger : Ui.Accent);
        }

        static void CitationMenu(Ped p, bool traffic)
        {
            var list = Data.Citations.Where(c => !traffic || c.Group.IndexOf("traffic", StringComparison.OrdinalIgnoreCase) >= 0 || c.Group.IndexOf("vehic", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (list.Count == 0) list = Data.Citations;
            var items = list.Take(40).Select(c => new Ui.Item(c.Name, c.Group + " - $" + c.Fine, () => GiveCitation(p, c))).ToList();
            Ui.OpenMenu("Fine", PoliceState.PersonaOf(p).FullName, items);
        }

        static void GiveCitation(Ped p, Citation c)
        {
            Persona per = PoliceState.PersonaOf(p);
            per.Citations++;
            PoliceState.Citations++;
            PoliceState.Record("Fine " + c.Name + " ($" + c.Fine + ") : " + per.FullName);
            Game.DisplayNotification("~b~Fine issued~s~~n~" + c.Name + " - ~g~$" + c.Fine + "~s~~n~" + per.FullName);
            p.PlayAmbientSpeech("GENERIC_CURSE_MED");
        }

        public static void Arrest(Ped p, bool cuff)
        {
            if (p == null || !p.IsValid() || p.IsPlayer) return;
            if (PoliceState.Has(PoliceState.NoArrest, p)) { Game.DisplayHelp("This person cannot be arrested."); return; }
            PoliceState.Mark(PoliceState.BeingArrested, p, true);
            PursuitEngine.RemovePed(p);
            p.IsPersistent = true; p.BlockPermanentEvents = true;
            Nat.Run(Hash.REMOVE_ALL_PED_WEAPONS, p.H, true);
            if (cuff) SetCuffed(p, true);
            PoliceState.Mark(PoliceState.BeingArrested, p, false);
            PoliceState.Mark(PoliceState.Stopped, p, false);
            PoliceState.Mark(PoliceState.Surrendered, p, false);
            if (!PoliceState.Has(PoliceState.Arrested, p))
            {
                PoliceState.Mark(PoliceState.Arrested, p, true);
                PoliceState.Arrests++;
                PoliceState.Record("Arrest: " + PoliceState.PersonaOf(p).FullName);
                LSPD_First_Response.Mod.API.Events.PedArrested(p, Entities.Player);
                Scanner.PlaySfx("CUFFS_TIGHTEN");
            }
            Game.DisplayHelp("Suspect cuffed. ~INPUT_CONTEXT~ (" + Config.InteractKey + "): escort, place in a vehicle, transport.", 5000);
        }

        public static void SetCuffed(Ped p, bool on)
        {
            if (p == null || !p.IsValid()) return;
            PoliceState.Mark(PoliceState.Cuffed, p, on);
            Nat.Run(Hash.SET_ENABLE_HANDCUFFS, p.H, on);
            if (on)
            {
                Nat.Run(Hash.CLEAR_PED_TASKS, p.H);
                new AnimationDictionary("mp_arresting").LoadAndWait();
                Nat.Run(Hash.TASK_PLAY_ANIM, p.H, "mp_arresting", "idle", 8f, -8f, -1, 49, 0f, false, false, false);
                p.KeepTasks = true;
            }
            else Nat.Run(Hash.STOP_ANIM_TASK, p.H, "mp_arresting", "idle", 3f);
        }

        static void ToggleEscort(Ped p)
        {
            if (PoliceState.Has(PoliceState.Escorted, p))
            {
                PoliceState.Mark(PoliceState.Escorted, p, false);
                Nat.Run(Hash.CLEAR_PED_TASKS, p.H);
                if (p.IsCuffed) SetCuffed(p, true);
                return;
            }
            PoliceState.Mark(PoliceState.Escorted, p, true);
            Nat.Run(Hash.TASK_FOLLOW_TO_OFFSET_OF_ENTITY, p.H, Entities.Player.H, 0.45f, -0.6f, 0f, 1.4f, -1, 0.6f, true);
            p.KeepTasks = true;
        }

        public static void PlaceInVehicle(Ped p)
        {
            Ped player = Entities.Player;
            Vehicle v = player.LastVehicle;
            if (v == null || !v.IsValid() || v.DistanceTo(player) > 12f)
            {
                v = null; float bd = 12f;
                foreach (GTA.Vehicle gv in GTA.World.GetNearbyVehicles(Nat.V(player.Position), 12f))
                { Vehicle c = Entities.Vehicle(gv.Handle); if (c == null) continue; float d = c.DistanceTo(player); if (d < bd && c.PassengerCapacity >= 1) { bd = d; v = c; } }
            }
            if (v == null) { Game.DisplayHelp("No vehicle nearby."); return; }
            int seat = v.IsSeatFree(1) ? 1 : v.IsSeatFree(2) ? 2 : v.IsSeatFree(0) ? 0 : -3;
            if (seat == -3) { Game.DisplayHelp("The vehicle is full."); return; }
            PoliceState.Mark(PoliceState.Escorted, p, false);
            PoliceState.Mark(PoliceState.InCustody, p, true);
            var vv = v;
            GameFiber.StartNew(() =>
            {
                Nat.Run(Hash.TASK_ENTER_VEHICLE, p.H, vv.H, 8000, seat, 1f, 1, 0);
                GameFiber.WaitUntil(() => !p.IsValid() || p.IsInVehicle(vv, false), 8000);
                if (p.IsValid() && !p.IsInVehicle(vv, false)) p.WarpIntoVehicle(vv, seat);
                if (p.IsValid()) { p.KeepTasks = true; Nat.Run(Hash.SET_PED_CAN_BE_DRAGGED_OUT, p.H, false); }
                var st = Data.NearestStation(vv.Position);
                if (st != null) Game.DisplayHelp("Take the suspect to the ~b~" + st.Name + "~s~ then press ~INPUT_CONTEXT~ near the entrance to book them.", 7000);
            }, "place in vehicle");
        }

        // Booking: player at a station (drop-off point) with suspects in custody in the car.
        static bool TryBook()
        {
            Ped player = Entities.Player;
            Station st = Data.NearestStation(player.Position);
            if (st == null || (player.DistanceTo(st.DropOff) > 25f && player.DistanceTo(st.Position) > 25f)) return false;
            // only suspects seated in a vehicle next to the officer are booked (brought in, not just standing nearby)
            var custody = PoliceState.InCustody.Select(Entities.Ped).Where(x => x != null && x.IsValid() && x.IsInAnyVehicle(false) && x.DistanceTo(player) < 15f).ToList();
            if (custody.Count == 0) return false;
            foreach (Ped s in custody)
            {
                PoliceState.Record("Booked at " + st.Name + " : " + PoliceState.PersonaOf(s).FullName);
                PoliceState.InCustody.Remove(s.H);
                PoliceState.Arrested.Remove(s.H);
                PoliceState.Cuffed.Remove(s.H);
                s.Delete();
            }
            Game.DisplayNotification("~b~" + st.Name + "~s~~n~" + custody.Count + " suspect(s) booked. Report filed.");
            Scanner.Play("CROOK_ARRESTED", null);
            return true;
        }

        public static void Release(Ped p, bool uncuff)
        {
            if (p == null || !p.IsValid()) return;
            if (uncuff) SetCuffed(p, false);
            foreach (var set in new[] { PoliceState.Stopped, PoliceState.Arrested, PoliceState.Escorted, PoliceState.Surrendered, PoliceState.InCustody })
                set.Remove(p.H);
            Nat.Run(Hash.CLEAR_PED_TASKS, p.H);
            p.BlockPermanentEvents = false; p.KeepTasks = false;
            Nat.Run(Hash.TASK_WANDER_STANDARD, p.H, 10f, 10);
            p.Dismiss();
        }

        // Per-frame hints (throttled): surrendered suspects nearby, station booking.
        public static void Tick()
        {
            if (DateTime.UtcNow < nextHint || Ui.MenuOpen) return;
            nextHint = DateTime.UtcNow.AddSeconds(1);
            Ped player = Entities.Player;
            foreach (int h in PoliceState.Escorted.ToList())
            {
                Ped p = Entities.Ped(h);
                if (p == null || !p.IsValid() || p.IsDead) PoliceState.Escorted.Remove(h);
            }
            foreach (int h in PoliceState.Surrendered)
            {
                Ped p = Entities.Ped(h);
                if (p != null && p.IsValid() && p.DistanceTo(player) < 3f && !PoliceState.Has(PoliceState.Arrested, p))
                { Game.DisplayHelp("~INPUT_CONTEXT~ (" + Config.InteractKey + ") to cuff the suspect.", 1100); return; }
            }
        }

        // Surrendered suspects: one press cuffs them directly (handled before the generic stop).
        public static bool TryCuffSurrendered()
        {
            Ped player = Entities.Player;
            foreach (int h in PoliceState.Surrendered.ToList())
            {
                Ped p = Entities.Ped(h);
                if (p != null && p.IsValid() && p.DistanceTo(player) < 3f) { Arrest(p, true); return true; }
            }
            return false;
        }
    }
}
