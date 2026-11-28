// Patrol engine state: duty, personas, vehicle records, suspect flags, contraband, cops, LSPDFR data files and
// configuration (scripts\RageBridge\RageBridge.ini).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using GTA.Native;
using LSPD_First_Response;
using LSPD_First_Response.Engine.Scripting;
using LSPD_First_Response.Engine.Scripting.Entities;
using LSPD_First_Response.Mod.API;
using Rage;

namespace RageBridge
{
    public static class Config
    {
        public static Keys DutyKey = Keys.P, InteractKey = Keys.E, TrafficStopKey = Keys.LShiftKey, BackupKey = Keys.B,
            ComputerKey = Keys.F10, AcceptKey = Keys.Y, EndCalloutKey = Keys.End;
        public static int CalloutMinSeconds = 60, CalloutMaxSeconds = 150, AcceptSeconds = 15, MaxPluginCrashes = 6, BackupLifetimeSeconds = 300;
        public static float ScannerVolume = 0.85f;
        public static bool RadioFilter = true, LoadThirdPartyPlugins = true, StationBlips = true, GiveLoadout = true, ScreenBlur = true;
        public static readonly HashSet<string> DisabledPlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static string File { get { return Path.Combine(Paths.BridgeDir, "RageBridge.ini"); } }

        public static void Load()
        {
            var ini = new InitializationFile(File);
            if (!ini.Exists()) return;
            DutyKey = ini.ReadEnum("Touches", "PriseDeService", DutyKey);
            InteractKey = ini.ReadEnum("Touches", "Interagir", InteractKey);
            TrafficStopKey = ini.ReadEnum("Touches", "ControleRoutier", TrafficStopKey);
            BackupKey = ini.ReadEnum("Touches", "Renforts", BackupKey);
            ComputerKey = ini.ReadEnum("Touches", "Ordinateur", ComputerKey);
            AcceptKey = ini.ReadEnum("Touches", "AccepterAppel", AcceptKey);
            EndCalloutKey = ini.ReadEnum("Touches", "TerminerAppel", EndCalloutKey);
            CalloutMinSeconds = ini.ReadInt32("Appels", "DelaiMinSecondes", CalloutMinSeconds);
            CalloutMaxSeconds = ini.ReadInt32("Appels", "DelaiMaxSecondes", CalloutMaxSeconds);
            AcceptSeconds = ini.ReadInt32("Appels", "DelaiAcceptationSecondes", AcceptSeconds);
            ScannerVolume = ini.ReadSingle("Radio", "Volume", ScannerVolume);
            RadioFilter = ini.ReadBoolean("Radio", "FiltreRadio", RadioFilter);
            LoadThirdPartyPlugins = ini.ReadBoolean("Plugins", "ChargerPluginsLSPDFR", LoadThirdPartyPlugins);
            MaxPluginCrashes = ini.ReadInt32("Plugins", "CrashsAvantDesactivation", MaxPluginCrashes);
            foreach (string p in ini.ReadString("Plugins", "Desactives", "").Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries)) DisabledPlugins.Add(p.Trim());
            StationBlips = ini.ReadBoolean("Service", "BlipsCommissariats", StationBlips);
            GiveLoadout = ini.ReadBoolean("Service", "EquipementDeService", GiveLoadout);
            BackupLifetimeSeconds = ini.ReadInt32("Renforts", "DureeSecondes", BackupLifetimeSeconds);
            ScreenBlur = ini.ReadBoolean("Interface", "FlouArrierePlan", ScreenBlur);
        }
    }

    // LSPDFR data files already on disk, reused as-is (read only): stations, regions, CompuLite citations/charges and
    // StopThePed conversation lines. Parsed off the game thread; empty lists until ready.
    public static class Data
    {
        public static List<Station> Stations = new List<Station>();
        public static Dictionary<string, string> Regions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static List<Citation> Citations = new List<Citation>();
        public static List<Charge> Charges = new List<Charge>();
        public static List<QA> TrafficQuestions = new List<QA>();
        public static List<QA> PedCalm = new List<QA>(), PedNervous = new List<QA>();
        public static volatile bool Ready;

        public static void LoadAsync()
        {
            var t = new Thread(Load) { IsBackground = true, Name = "RageBridge data" };
            t.Start();
        }

        static string Read(string path) { return File.Exists(path) ? File.ReadAllText(path) : null; }

        static void Load()
        {
            string d = Path.Combine(Paths.LspdfrData, "data");
            Try("stations", () => { string x = Read(Path.Combine(d, "stations.xml")); if (x != null) Stations = DataRules.ParseStations(x); });
            Try("regions", () => { string x = Read(Path.Combine(d, "regions.xml")); if (x != null) Regions = DataRules.ParseRegions(x); });
            string cl = Path.Combine(Paths.LspdfrPlugins, "CompuLite");
            Try("citations", () => { string x = Read(Path.Combine(cl, "Citations.xml")); Citations = x != null ? DataRules.ParseCitations(x) : DefaultCitations(); });
            Try("charges", () => { string x = Read(Path.Combine(cl, "Charges.xml")); if (x != null) Charges = DataRules.ParseCharges(x); });
            string stp = Path.Combine(Paths.LspdfrPlugins, "StopThePed");
            Try("questions", () => { string x = Read(Path.Combine(stp, "TrafficStopQuestions.xml")); if (x != null) TrafficQuestions = DataRules.ParseQuestions(x); });
            Try("answers", () =>
            {
                string x = Read(Path.Combine(stp, "PedAnswers.xml"));
                if (x != null) { PedCalm = DataRules.ParsePedAnswers(x, false); PedNervous = DataRules.ParsePedAnswers(x, true); }
            });
            if (Citations.Count == 0) Citations = DefaultCitations();
            if (Stations.Count == 0) Stations.Add(new Station { Name = "Mission Row Police Station", Agency = "lspd", Position = new Vector3(441.2f, -981.9f, 30.7f), DropOff = new Vector3(463.0f, -1014.4f, 28.1f), Heading = 90f });
            Ready = true;
            Log.Write("Data: " + Stations.Count + " stations, " + Regions.Count + " zones, " + Citations.Count + " citations, " + Charges.Count + " charges, " + TrafficQuestions.Count + " questions, " + PedCalm.Count + " ped lines");
        }

        static void Try(string what, Action a) { try { a(); } catch (Exception e) { Log.Error("data " + what, e); } }

        static List<Citation> DefaultCitations()
        {
            return new List<Citation> {
                new Citation { Group = "Traffic", Name = "Speeding", Fine = 250 }, new Citation { Group = "Traffic", Name = "Running a red light", Fine = 300 },
                new Citation { Group = "Traffic", Name = "Reckless driving", Fine = 750 }, new Citation { Group = "Traffic", Name = "No insurance", Fine = 500 },
                new Citation { Group = "Traffic", Name = "Expired registration", Fine = 200 }, new Citation { Group = "Public", Name = "Jaywalking", Fine = 100 } };
        }

        public static Station NearestStation(Vector3 pos)
        {
            Station best = null; float bd = float.MaxValue;
            foreach (Station s in Stations) { float d = s.Position.DistanceTo(pos); if (d < bd) { bd = d; best = s; } }
            return best;
        }
    }

    public static class Zones
    {
        static readonly Dictionary<string, WorldZone> cache = new Dictionary<string, WorldZone>();
        public static WorldZone At(Vector3 pos)
        {
            string code = Nat.Call<string>(Hash.GET_NAME_OF_ZONE, pos.X, pos.Y, pos.Z) ?? "SANAND";
            WorldZone z;
            if (cache.TryGetValue(code, out z)) return z;
            string label = Nat.Call<string>(Hash.GET_FILENAME_FOR_AUDIO_CONVERSATION, code) ?? code;
            string region;
            Data.Regions.TryGetValue(code, out region);
            EWorldZoneCounty county = region == null ? (pos.Y > 1000f ? EWorldZoneCounty.BlaineCounty : EWorldZoneCounty.LosSantos)
                : region.StartsWith("LosSantosCity") ? EWorldZoneCounty.LosSantos
                : region.StartsWith("LosSantosCounty") ? EWorldZoneCounty.LosSantosCounty
                : region.StartsWith("NorthYankton") ? EWorldZoneCounty.NorthYankton
                : region.StartsWith("CayoPerico") ? EWorldZoneCounty.CayoPerico : EWorldZoneCounty.BlaineCounty;
            z = new WorldZone(code, label, county, ScannerRules.BestArea(label, Scanner.Keys));
            if (Data.Ready) cache[code] = z;
            return z;
        }
    }

    public static class Agencies
    {
        public static string LocalAgency(Vector3 pos)
        {
            string street = World.GetStreetName(pos) ?? "";
            if (street.Contains("Fwy") || street.Contains("Freeway")) return "sahp";
            return Zones.At(pos).County == EWorldZoneCounty.LosSantos ? "lspd" : "lssd";
        }
        public static string[] AllFor(Vector3 pos) { return new[] { LocalAgency(pos), "sahp" }; }
    }

    public sealed class VehicleRecord
    {
        public string Owner, Advisory = "";
        public bool Registered = true, Insured = true, Stolen;
    }

    public static class PoliceState
    {
        public static bool OnDuty;
        public static bool AvailableForCalls = true;
        public static int Arrests, Citations, CalloutsDone, Pursuits;
        public static readonly List<string> History = new List<string>();

        static readonly Dictionary<int, Persona> personas = new Dictionary<int, Persona>();
        static readonly Dictionary<int, VehicleRecord> vehicles = new Dictionary<int, VehicleRecord>();
        static readonly Dictionary<int, float> resistance = new Dictionary<int, float>();
        static readonly Dictionary<int, List<PedContraband>> contraband = new Dictionary<int, List<PedContraband>>();
        static readonly HashSet<int> madeCops = new HashSet<int>();
        public static readonly HashSet<int> Stopped = new HashSet<int>(), Arrested = new HashSet<int>(), BeingArrested = new HashSet<int>(),
            Escorted = new HashSet<int>(), Frisked = new HashSet<int>(), Identified = new HashSet<int>(), Surrendered = new HashSet<int>(),
            BusyCops = new HashSet<int>(), NoArrest = new HashSet<int>(), NoPullover = new HashSet<int>(), Cuffed = new HashSet<int>(), InCustody = new HashSet<int>();

        public static bool Has(HashSet<int> set, Ped p) { return p != null && set.Contains(p.H); }
        public static void Mark(HashSet<int> set, Ped p, bool on) { if (p == null) return; if (on) set.Add(p.H); else set.Remove(p.H); }
        public static bool IsCuffed(int h) { return Cuffed.Contains(h); }

        public static void Record(string line)
        {
            History.Insert(0, World.TimeOfDay.ToString(@"hh\:mm") + "  " + line);
            if (History.Count > 60) History.RemoveAt(History.Count - 1);
        }

        public static Persona PersonaOf(Ped ped)
        {
            if (ped == null) return null;
            Persona p;
            if (personas.TryGetValue(ped.H, out p)) return p;
            Gender g = ped.IsValid() ? (ped.IsMale ? Gender.Male : Gender.Female) : Gender.Random;
            p = PersonaRules.Generate(g, PedModelAge.Unknown, ped.H * 7919 ^ (int)ped.Model.Hash);
            p.RuntimeInfo.ExistsInGame = true;
            p.RuntimeInfo.IsCop = IsCop(ped);
            if (p.RuntimeInfo.IsCop) { p.Wanted = false; p.AdvisoryText = ""; p.ELicenseState = ELicenseState.Valid; }
            personas[ped.H] = p;
            return p;
        }
        public static void SetPersona(Ped ped, Persona p) { if (ped != null && p != null) personas[ped.H] = p; }

        public static VehicleRecord RecordOf(Vehicle v)
        {
            VehicleRecord r;
            if (vehicles.TryGetValue(v.H, out r)) return r;
            var rnd = new Random(v.H * 31 + (int)v.Model.Hash);
            Ped d = v.Driver;
            r = new VehicleRecord();
            r.Owner = d != null && !d.IsPlayer && rnd.Next(100) < 75 ? PersonaOf(d).FullName : PersonaRules.Generate(Gender.Random, PedModelAge.Unknown, rnd.Next()).FullName;
            r.Stolen = v.IsStolen || rnd.Next(100) < 3;
            r.Registered = rnd.Next(100) < 90;
            r.Insured = rnd.Next(100) < 88;
            if (r.Stolen) r.Advisory = "Reported stolen";
            vehicles[v.H] = r;
            return r;
        }
        public static string VehicleOwner(Vehicle v) { return v == null ? "" : RecordOf(v).Owner; }
        public static void SetVehicleOwner(Vehicle v, string name) { if (v != null) RecordOf(v).Owner = name; }
        public static void SetVehicleAdvisory(Vehicle v, string text) { if (v != null) RecordOf(v).Advisory = text ?? ""; }

        public static float ResistanceOf(Ped ped)
        {
            if (ped == null) return 0f;
            float r;
            if (resistance.TryGetValue(ped.H, out r)) return r;
            return PersonaRules.BaseResistance(PersonaOf(ped), ContrabandOf(ped).Any(c => c.Type == ContrabandType.Weapon || c.Type == ContrabandType.Narcotics));
        }
        public static void SetResistance(Ped ped, float chance) { if (ped != null) resistance[ped.H] = chance > 1f ? chance / 100f : chance; }

        static readonly string[] drugs = { "Bag of cannabis", "Cocaine (small amount)", "Unprescribed pills", "Seringue", "Crystal meth" };
        static readonly string[] misc = { "Portefeuille", "Telephone", "Car keys", "Briquet", "Pack of cigarettes", "Receipt" };
        public static List<PedContraband> ContrabandOf(Ped ped)
        {
            if (ped == null) return new List<PedContraband>();
            List<PedContraband> l;
            if (contraband.TryGetValue(ped.H, out l)) return l;
            l = new List<PedContraband>();
            var r = new Random(ped.H * 104729);
            l.Add(new PedContraband(ContrabandType.Misc, misc[r.Next(misc.Length)]));
            Persona p = PersonaOf(ped);
            int roll = r.Next(100);
            if (roll < (p.Wanted ? 30 : 8)) l.Add(new PedContraband(ContrabandType.Narcotics, drugs[r.Next(drugs.Length)]));
            if (Nat.Call<bool>(Hash.IS_PED_ARMED, ped.H, 6)) l.Add(new PedContraband(ContrabandType.Weapon, "Firearm"));
            else if (r.Next(100) < (p.Wanted ? 25 : 4)) l.Add(new PedContraband(ContrabandType.Weapon, r.Next(2) == 0 ? "Couteau" : "Undeclared pistol"));
            contraband[ped.H] = l;
            return l;
        }
        public static void AddContraband(Ped ped, PedContraband c) { if (ped != null) ContrabandOf(ped).Add(c); }
        public static void RemoveContraband(Ped ped, PedContraband c) { if (ped != null) ContrabandOf(ped).Remove(c); }
        public static void ClearContraband(Ped ped) { if (ped != null) contraband[ped.H] = new List<PedContraband>(); }

        public static bool IsCop(Ped ped)
        {
            if (ped == null || !ped.IsValid()) return false;
            if (madeCops.Contains(ped.H)) return true;
            int type = Nat.Call<int>(Hash.GET_PED_TYPE, ped.H);
            return type == 6 || type == 27 || Nat.Call<uint>(Hash.GET_PED_RELATIONSHIP_GROUP_HASH, ped.H) == Nat.Joaat("COP");
        }
        public static void MakeCop(Ped ped)
        {
            if (ped == null || !ped.IsValid() || ped.IsPlayer) return;
            madeCops.Add(ped.H);
            Nat.Run(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, ped.H, Nat.Joaat("COP"));
            Nat.Run(Hash.SET_PED_AS_COP, ped.H, true);
            Persona p; if (personas.TryGetValue(ped.H, out p)) p.RuntimeInfo.IsCop = true;
        }

        public static void ForgetHandle(int h)
        {
            foreach (var set in new[] { Stopped, Arrested, BeingArrested, Escorted, Frisked, Identified, Surrendered, BusyCops, NoArrest, NoPullover, Cuffed, InCustody })
                set.Remove(h);
            personas.Remove(h); vehicles.Remove(h); resistance.Remove(h); contraband.Remove(h); madeCops.Remove(h);
        }

        // Session reset when going off duty; personas stay so a ped keeps its identity.
        public static void ClearSuspects()
        {
            Stopped.Clear(); BeingArrested.Clear(); Escorted.Clear(); Surrendered.Clear(); BusyCops.Clear();
        }

        public static void Prune()
        {
            foreach (var set in new[] { Stopped, Arrested, BeingArrested, Escorted, Frisked, Identified, Surrendered, BusyCops, NoArrest, NoPullover, Cuffed, InCustody })
                set.RemoveWhere(h => !Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, h));
            foreach (int h in vehicles.Keys.Where(h => !Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, h)).ToList()) vehicles.Remove(h);
            foreach (int h in personas.Keys.Where(h => !Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, h)).ToList()) personas.Remove(h);
            foreach (int h in contraband.Keys.Where(h => !Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, h)).ToList()) contraband.Remove(h);
            madeCops.RemoveWhere(h => !Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, h));
        }
    }
}
