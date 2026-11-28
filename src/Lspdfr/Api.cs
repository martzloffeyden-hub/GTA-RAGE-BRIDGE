// Rage Bridge V - clean-room facade of the LSPDFR plugin API (names/signatures/enum values match what installed
// plugins were compiled against); every call is served by the bridge's own patrol engine (RageBridge.Police*).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Rage;
using RageBridge;

namespace LSPD_First_Response
{
    public enum Gender { Male = 0, Female = 1, Random = 2 }
    public enum EBackupResponseType { Code2 = 0, Code3 = 1, Pursuit = 2, SuspectTransporter = 3 }
    public enum EBackupUnitType { LocalUnit = 0, StateUnit = 1, SwatTeam = 2, NooseTeam = 3, AirUnit = 4, NooseAirUnit = 5, Ambulance = 6, Firetruck = 7, PrisonerTransport = 8 }
}

namespace LSPD_First_Response.Engine.Scripting
{
    public enum EWorldZoneCounty { LosSantos = 0, LosSantosCounty = 1, BlaineCounty = 2, NorthYankton = 3, CayoPerico = 4 }

    public class WorldZone
    {
        [Flags] public enum WorldZoneFlags { None = 0, Highway = 1 }
        readonly string game, real, audio;
        readonly EWorldZoneCounty county;
        internal WorldZone(string game, string real, EWorldZoneCounty county, string audio) { this.game = game; this.real = real; this.county = county; this.audio = audio; }
        public WorldZoneFlags Flags { get { return WorldZoneFlags.None; } }
        public string GameName { get { return game; } }
        public string RealAreaName { get { return real; } }
        public EWorldZoneCounty County { get { return county; } }
        public string CallPrefix { get { return county == EWorldZoneCounty.LosSantos ? "ADAM" : "LINCOLN"; } }
        public string AudioName { get { return audio; } }
        public static bool IsPositionOnHeistIsland(Vector3 position) { return position.X > 3500f && position.Y < -4000f; }
    }

    public abstract class ScriptComponent
    {
        public virtual void Process() { }
    }
}

namespace LSPD_First_Response.Engine.Scripting.Entities
{
    public enum ContrabandType { Contraband = 0, Weapon = 1, Narcotics = 2, Identification = 3, Misc = 4 }
    public enum ELicenseState { None = 0, Unlicensed = 1, Expired = 2, Valid = 3, Suspended = 4 }
    public enum PedModelAge { Young = 0, Middle = 1, Old = 2, Unknown = 3 }

    public class VehicleSkin
    {
        public VehicleSkin(Model model, string plate) { Model = model; LicensePlate = plate; }
        public Model Model { get; set; }
        public string LicensePlate { get; set; }
    }

    public class VehicleInformation
    {
        readonly VehicleSkin skin;
        public VehicleInformation(VehicleSkin skin) { this.skin = skin; }
        public VehicleSkin Skin { get { return skin; } }
    }

    public class RuntimePersonaInformation
    {
        public RuntimePersonaInformation() { ModelAge = PedModelAge.Unknown; }
        public bool ExistsInGame { get; internal set; }
        public bool IsAgent { get; set; }
        public bool IsCop { get; set; }
        public PedModelAge ModelAge { get; internal set; }
    }

    public class WantedInformation
    {
        public WantedInformation() { LastSeenUtc = DateTime.UtcNow; }
        public bool CanBeSearchedInManhunt { get; set; }
        public bool CarriesEvidence { get; set; }
        public bool EscapedInVehicle { get; set; }
        public VehicleInformation GetawayCar { get; set; }
        public bool IsWantedInManhunt { get; set; }
        public DateTime LastSeenUtc { get; set; }
        public Vector3 LastSeenPosition { get; set; }
        public void Update(Persona persona) { LastSeenUtc = DateTime.UtcNow; }
    }

    public class Persona
    {
        public Persona(string forename, string surname, Gender gender) : this(forename, surname, gender, PersonaRules.RandomBirthday(PedModelAge.Middle), null) { }
        public Persona(string forename, string surname, Gender gender, string model) : this(forename, surname, gender, PersonaRules.RandomBirthday(PedModelAge.Middle), model) { }
        public Persona(string forename, string surname, Gender gender, DateTime birthday) : this(forename, surname, gender, birthday, null) { }
        public Persona(string forename, string surname, Gender gender, DateTime birthday, string model)
        {
            Forename = forename; Surname = surname;
            Gender = gender == Gender.Random ? (Rng.Chance(0.5) ? Gender.Male : Gender.Female) : gender;
            Birthday = birthday; Model = model;
            ELicenseState = ELicenseState.Valid;
            RuntimeInfo = new RuntimePersonaInformation();
            WantedInformation = new WantedInformation();
            AdvisoryText = "";
        }

        public string Forename { get; set; }
        public string Surname { get; set; }
        public string FullName { get { return Forename + " " + Surname; } }
        public Gender Gender { get; set; }
        public DateTime Birthday { get; set; }
        public DateTime BirthDay { get { return Birthday; } }
        public int Age { get { return PersonaRules.AgeOn(Birthday, DateTime.Today); } }
        public bool Wanted { get; set; }
        public int Citations { get; set; }
        public int TimesStopped { get; set; }
        public ELicenseState ELicenseState { get; set; }
        public string AdvisoryText { get; set; }
        public string Model { get; set; }
        public PedModelAge ModelAge { get { return RuntimeInfo == null ? PedModelAge.Unknown : RuntimeInfo.ModelAge; } }
        public RuntimePersonaInformation RuntimeInfo { get; set; }
        public WantedInformation WantedInformation { get; set; }
        public bool IsCop { get { return RuntimeInfo != null && RuntimeInfo.IsCop; } }
        public string ToNameAndDOBString() { return FullName + " (" + Birthday.ToString("MM/dd/yyyy") + ")"; }
        public override string ToString() { return FullName; }
    }

    public static class PersonaHelper
    {
        public static Persona GenerateNewPersona() { return GenerateNewPersona(Gender.Random, PedModelAge.Unknown); }
        public static Persona GenerateNewPersona(Gender gender) { return GenerateNewPersona(gender, PedModelAge.Unknown); }
        public static Persona GenerateNewPersona(Gender gender, PedModelAge age) { return PersonaRules.Generate(gender, age, Rng.Next(int.MaxValue)); }
        public static DateTime GetRandomBirthday() { return PersonaRules.RandomBirthday(PedModelAge.Unknown); }
        public static DateTime GetRandomBirthday(PedModelAge age) { return PersonaRules.RandomBirthday(age); }
        public static DateTime GetRandomBirthday(string model) { return PersonaRules.RandomBirthday(PersonaRules.EstimateAge(model)); }
        public static Tuple<string, string> GetRandomName(Gender gender) { var p = GenerateNewPersona(gender); return Tuple.Create(p.Forename, p.Surname); }
        public static string GetRandomFullName() { return GenerateNewPersona().FullName; }
        public static PedModelAge EstimatePedModelAge(string model) { return PersonaRules.EstimateAge(model); }
        public static int GetResistanceChance(Ped ped, bool useWantedFlag) { return (int)(PoliceState.ResistanceOf(ped) * 100); }
        public static string StoreLocally(Persona persona) { return persona == null ? "" : persona.FullName; }
        public static string StoreLocally(IEnumerable<Persona> personas) { return ""; }
        public static void StoreOnline(Persona persona) { }
    }
}

namespace LSPD_First_Response.Mod.API
{
    using LSPD_First_Response.Engine.Scripting;
    using LSPD_First_Response.Engine.Scripting.Entities;
    using LSPD_First_Response.Mod.Callouts;

    // Opaque handle LSPDFR hands out for callouts, pursuits and pullovers.
    public class LHandle
    {
        internal readonly object Target;
        internal LHandle(object target) { Target = target; }
        public override string ToString() { return "LHandle(" + Target + ")"; }
    }

    public enum EntityLookedUpOrigin { PoliceComputer = 0, PoliceRadio = 1 }

    public class PedContraband
    {
        public PedContraband(ContrabandType type, string name) { Type = type; Name = name; }
        public ContrabandType Type { get; private set; }
        public string Name { get; private set; }
    }

    public class PedPursuitAttributes
    {
        public PedPursuitAttributes()
        {
            MaxDrivingSpeed = 45f; MinDrivingSpeed = 15f; HandlingAbility = 0.8f; HandlingAbilityTurns = 0.8f;
            SurrenderChancePitted = 15f; SurrenderChanceTireBurst = 20f; SurrenderChanceCarBadlyDamaged = 30f;
            SurrenderChancePittedAndCrashed = 40f; SurrenderChancePittedAndSlowedDown = 35f; SurrenderChanceTireBurstAndCrashed = 45f;
            AverageSurrenderTime = 12000; AverageFightTime = 15000; AverageBurstTireSurrenderTime = 20000; BurstTireSurrenderMult = 1f;
            ExhaustionInterval = 60000; ExhaustionDuration = 5000; HandlingAbilityBurstTireMult = 0.6f;
            MaxTurnAggressiveness = 1f; MinTurnAggressiveness = 0.5f;
        }
        public float MaxDrivingSpeed { get; set; }
        public float MinDrivingSpeed { get; set; }
        public float HandlingAbility { get; set; }
        public float HandlingAbilityTurns { get; set; }
        public float HandlingAbilityBurstTireMult { get; set; }
        public float SurrenderChancePitted { get; set; }
        public float SurrenderChancePittedAndCrashed { get; set; }
        public float SurrenderChancePittedAndSlowedDown { get; set; }
        public float SurrenderChanceTireBurst { get; set; }
        public float SurrenderChanceTireBurstAndCrashed { get; set; }
        public float SurrenderChanceCarBadlyDamaged { get; set; }
        public int AverageSurrenderTime { get; set; }
        public int AverageFightTime { get; set; }
        public int AverageBurstTireSurrenderTime { get; set; }
        public float BurstTireSurrenderMult { get; set; }
        public int ExhaustionInterval { get; set; }
        public int ExhaustionDuration { get; set; }
        public float MaxTurnAggressiveness { get; set; }
        public float MinTurnAggressiveness { get; set; }
    }

    public abstract class Plugin
    {
        protected Plugin() { }
        internal bool exceptionOccured;
        public bool ExceptionOccured { get { return exceptionOccured; } }
        public abstract void Initialize();
        public virtual void InitializeAgain() { }
        public abstract void Finally();
    }

    public static class Events
    {
        public delegate void SingleLHandleEventHandler(LHandle handle);
        public delegate void CalloutEventHandler(LHandle handle);
        public delegate void OnPulloverEndedEventHandler(LHandle pullover, bool normalEnding);
        public delegate void OnPedArrestedEventHandler(Ped suspect, Ped arrestingOfficer);
        public delegate void PedFriskedEventHandler(Ped suspect, Ped friskingOfficer);
        public delegate void PedSwitchedAnimatedWeaponEventHandler(Ped ped, WeaponDescriptor weapon);
        public delegate void OnePedEventHandler(Ped ped);
        public delegate void BackupUnitCreatedEventHandler(Vehicle vehicle, Vector3 position, EBackupResponseType response, EBackupUnitType unit, string agency);
        public delegate void PursuitSuspectEscapedEventHandler(LHandle pursuit, Ped suspect, Persona persona, VehicleSkin vehicle, bool inVehicle);
        public delegate void PursuitSuspectEscapingEventHandler(LHandle pursuit, Ped suspect);
        public delegate void PedPresentedIdEventHandler(Ped ped, LHandle pullover, LHandle pedInteraction);
        public delegate void PulloverTalkingToPedAvailableEventHandler(LHandle pullover, Ped ped);
        public delegate void PursuitPedHasVisualChangedEventHandler(LHandle pursuit, Ped ped, bool visual, bool longer);
        public delegate void PedLookedUpEventHandler(Ped ped, Persona persona, string info, EntityLookedUpOrigin origin);
        public delegate void VehicleLookedUpEventHandler(Vehicle vehicle, string info, EntityLookedUpOrigin origin);
        public delegate void PulloverAskedPedToLeaveVehicleEventHandler(LHandle pullover, Ped ped, Vehicle vehicle);
        public delegate void EvidenceMarkerEventHandler(LHandle handle, Rage.Object marker);
        public delegate void ContrabandEventHandler(Ped ped, PedContraband contraband);

        public static event SingleLHandleEventHandler OnBeforeCalloutDisplayed;
        public static event SingleLHandleEventHandler OnCalloutDisplayed;
        public static event SingleLHandleEventHandler OnCalloutAccepted;
        public static event SingleLHandleEventHandler OnCalloutNotAccepted;
        public static event SingleLHandleEventHandler OnCalloutFinished;
        public static event OnPedArrestedEventHandler OnPedArrested;
        public static event SingleLHandleEventHandler OnPulloverStarted;
        public static event SingleLHandleEventHandler OnPulloverDriverStopped;
        public static event SingleLHandleEventHandler OnPulloverOfficerApproachDriver;
        public static event OnPulloverEndedEventHandler OnPulloverEnded;
        public static event SingleLHandleEventHandler OnPursuitStarted;
        public static event SingleLHandleEventHandler OnPursuitEnded;
        public static event OnePedEventHandler OnPedStopped;
        public static event PedPresentedIdEventHandler OnPedPresentedId;
        public static event PursuitSuspectEscapedEventHandler OnPursuitSuspectEscaped;
        public static event PursuitSuspectEscapingEventHandler OnPursuitSuspectEscaping;
        public static event Action OnPlayerBadgeShown;
        public static event PedSwitchedAnimatedWeaponEventHandler OnPedSwitchedWeaponAnimated;
        public static event BackupUnitCreatedEventHandler OnBackupUnitCreated;
        public static event PulloverTalkingToPedAvailableEventHandler OnPulloverTalkingToPedAvailable;
        public static event PulloverTalkingToPedAvailableEventHandler OnPulloverTalkingToPed;
        public static event PursuitPedHasVisualChangedEventHandler OnPursuitPedHasVisualChanged;
        public static event PedFriskedEventHandler OnPedFrisked;
        public static event PedLookedUpEventHandler OnPedLookedUp;
        public static event VehicleLookedUpEventHandler OnVehicleLookedUp;
        public static event PulloverAskedPedToLeaveVehicleEventHandler OnPulloverAskedPedToLeaveVehicle;
        public static event EvidenceMarkerEventHandler OnPlayerPlacedEvidenceMarker;
        public static event EvidenceMarkerEventHandler OnPlayerRemovingEvidenceMarker;
        public static event ContrabandEventHandler OnPedContrabandFound;

        // Every raise isolates subscribers: one faulty plugin handler must not break the engine or other plugins.
        static void Each(Delegate d, Action<Delegate> call)
        {
            if (d == null) return;
            foreach (Delegate h in d.GetInvocationList())
            {
                try { call(h); }
                catch (Exception e) { Log.Error("event handler " + h.Method.DeclaringType, e); PluginManager.ReportCrash(PluginManager.OwnerOf(h.Method), e); }
            }
        }
        internal static void BeforeCalloutDisplayed(LHandle h) { Each(OnBeforeCalloutDisplayed, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void CalloutDisplayed(LHandle h) { Each(OnCalloutDisplayed, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void CalloutAccepted(LHandle h) { Each(OnCalloutAccepted, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void CalloutNotAccepted(LHandle h) { Each(OnCalloutNotAccepted, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void CalloutFinished(LHandle h) { Each(OnCalloutFinished, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void PedArrested(Ped s, Ped o) { Each(OnPedArrested, d => ((OnPedArrestedEventHandler)d)(s, o)); }
        internal static void PulloverStarted(LHandle h) { Each(OnPulloverStarted, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void PulloverDriverStopped(LHandle h) { Each(OnPulloverDriverStopped, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void PulloverOfficerApproachDriver(LHandle h) { Each(OnPulloverOfficerApproachDriver, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void PulloverEnded(LHandle h, bool normal) { Each(OnPulloverEnded, d => ((OnPulloverEndedEventHandler)d)(h, normal)); }
        internal static void PursuitStarted(LHandle h) { Each(OnPursuitStarted, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void PursuitEnded(LHandle h) { Each(OnPursuitEnded, d => ((SingleLHandleEventHandler)d)(h)); }
        internal static void PedStopped(Ped p) { Each(OnPedStopped, d => ((OnePedEventHandler)d)(p)); }
        internal static void PedPresentedId(Ped p, LHandle pull) { Each(OnPedPresentedId, d => ((PedPresentedIdEventHandler)d)(p, pull, null)); }
        internal static void SuspectEscaped(LHandle h, Ped p, Persona per, bool inVeh) { Each(OnPursuitSuspectEscaped, d => ((PursuitSuspectEscapedEventHandler)d)(h, p, per, null, inVeh)); }
        internal static void SuspectEscaping(LHandle h, Ped p) { Each(OnPursuitSuspectEscaping, d => ((PursuitSuspectEscapingEventHandler)d)(h, p)); }
        internal static void BadgeShown() { Each(OnPlayerBadgeShown, d => ((Action)d)()); }
        internal static void BackupCreated(Vehicle v, Vector3 pos, EBackupResponseType r, EBackupUnitType u, string agency) { Each(OnBackupUnitCreated, d => ((BackupUnitCreatedEventHandler)d)(v, pos, r, u, agency)); }
        internal static void TalkingAvailable(LHandle h, Ped p) { Each(OnPulloverTalkingToPedAvailable, d => ((PulloverTalkingToPedAvailableEventHandler)d)(h, p)); }
        internal static void TalkingToPed(LHandle h, Ped p) { Each(OnPulloverTalkingToPed, d => ((PulloverTalkingToPedAvailableEventHandler)d)(h, p)); }
        internal static void VisualChanged(LHandle h, Ped p, bool visual) { Each(OnPursuitPedHasVisualChanged, d => ((PursuitPedHasVisualChangedEventHandler)d)(h, p, visual, false)); }
        internal static void PedFrisked(Ped s, Ped o) { Each(OnPedFrisked, d => ((PedFriskedEventHandler)d)(s, o)); }
        internal static void PedLookedUp(Ped p, Persona per) { Each(OnPedLookedUp, d => ((PedLookedUpEventHandler)d)(p, per, "", EntityLookedUpOrigin.PoliceComputer)); }
        internal static void VehicleLookedUp(Vehicle v) { Each(OnVehicleLookedUp, d => ((VehicleLookedUpEventHandler)d)(v, "", EntityLookedUpOrigin.PoliceComputer)); }
        internal static void AskedToLeave(LHandle h, Ped p, Vehicle v) { Each(OnPulloverAskedPedToLeaveVehicle, d => ((PulloverAskedPedToLeaveVehicleEventHandler)d)(h, p, v)); }
        internal static void ContrabandFound(Ped p, PedContraband c) { Each(OnPedContrabandFound, d => ((ContrabandEventHandler)d)(p, c)); }
        // Declared for binary compatibility; the bridge has no animated weapon switch or evidence markers.
        internal static bool HasUnusedSubscribers() { return OnPedSwitchedWeaponAnimated != null || OnPlayerPlacedEvidenceMarker != null || OnPlayerRemovingEvidenceMarker != null; }
    }

    public class Functions
    {
        public delegate void OnDutyStateChangedEventHandler(bool onDuty);
        public delegate void StartTaskParkVehicleDelegate(object sender, Ped driver, bool success, bool timedOut);
        public static event OnDutyStateChangedEventHandler OnOnDutyStateChanged;
        public static event Action PlayerWentOnDutyFinishedSelection;

        internal static void RaiseDuty(bool onDuty)
        {
            var d = OnOnDutyStateChanged;
            if (d != null)
                foreach (OnDutyStateChangedEventHandler h in d.GetInvocationList())
                {
                    // Plugins register callouts and start fibers here: run each handler as its owning plugin.
                    string owner = PluginManager.OwnerOf(h.Method);
                    string prev = Fibers.LoadingPlugin; Fibers.LoadingPlugin = owner;
                    try { h(onDuty); }
                    catch (Exception e) { Log.Error("OnDutyStateChanged " + owner, e); PluginManager.ReportCrash(owner, e); }
                    finally { Fibers.LoadingPlugin = prev; }
                }
            if (onDuty)
            {
                var f = PlayerWentOnDutyFinishedSelection;
                if (f != null) try { f(); } catch (Exception e) { Log.Error("PlayerWentOnDutyFinishedSelection", e); }
            }
        }

        public Functions() { }

        // ---- duty / player ----
        public static bool IsPlayerOnDuty() { return PoliceState.OnDuty; }
        public static bool IsPlayerAvailableForCalls() { return PoliceState.AvailableForCalls; }
        public static void SetPlayerAvailableForCalls(bool value) { PoliceState.AvailableForCalls = value; }
        public static bool IsPlayerInCharacterSwitch() { return Nat.Call<bool>(GTA.Native.Hash.IS_PLAYER_SWITCH_IN_PROGRESS); }
        public static bool IsPoliceComputerActive() { return Mdt.IsOpen; }
        public static bool IsPlayerInStationMenu() { return false; }
        public static Version GetVersion() { return new Version(0, 4, 9695, 26411); }
        public static Assembly[] GetAllUserPlugins() { return PluginManager.LoadedAssemblies(); }
        public static string GetCurrentAgencyScriptName() { return Agencies.LocalAgency(Entities.Player.Position); }
        public static string[] GetAllAgenciesForPosition(Vector3 position) { return Agencies.AllFor(position); }
        public static WorldZone GetZoneAtPosition(Vector3 position) { return Zones.At(position); }
        public static string GetNameOfSeat(int seatIndex) { return seatIndex == -1 ? "Driver" : seatIndex == 0 ? "Passenger" : "Rear " + seatIndex; }

        // ---- callouts ----
        public static void RegisterCallout(Type type) { CalloutEngine.Register(type); }
        public static void StartCallout(string name) { CalloutEngine.ForceStart(name); }
        public static void StopCurrentCallout() { CalloutEngine.StopCurrent(); }
        public static bool IsCalloutRunning() { return CalloutEngine.Current != null && CalloutEngine.Current.AcceptanceState == CalloutAcceptanceState.Running; }
        public static LHandle GetCurrentCallout() { return CalloutEngine.Current == null ? null : CalloutEngine.Current.Handle; }
        public static CalloutAcceptanceState GetCalloutAcceptanceState(LHandle callout) { var c = callout == null ? null : callout.Target as Callout; return c == null ? CalloutAcceptanceState.Ended : c.AcceptanceState; }
        public static string GetCalloutName(LHandle callout) { var c = callout == null ? null : callout.Target as Callout; return c == null ? "" : c.ScriptInfo.Name; }
        public static string GetCalloutFriendlyName(LHandle callout) { var c = callout == null ? null : callout.Target as Callout; return c == null ? "" : c.FriendlyName; }
        public static void AcceptPendingCallout(LHandle callout) { CalloutEngine.AcceptPending(); }

        // ---- persona / records ----
        public static Persona GetPersonaForPed(Ped ped) { return PoliceState.PersonaOf(ped); }
        public static void SetPersonaForPed(Ped ped, Persona persona) { PoliceState.SetPersona(ped, persona); }
        public static string GetVehicleOwnerName(Vehicle vehicle) { return PoliceState.VehicleOwner(vehicle); }
        public static void SetVehicleOwnerName(Vehicle vehicle, string name) { PoliceState.SetVehicleOwner(vehicle, name); }
        public static void SetVehicleAdvisoryText(Vehicle vehicle, string text) { PoliceState.SetVehicleAdvisory(vehicle, text); }
        public static void DisplayPedId(Ped ped, bool noDelay) { Interaction.ShowId(ped); }
        public static void DisplayVehicleRecord(Vehicle vehicle, bool noDelay) { Interaction.ShowVehicleRecord(vehicle); }
        public static void AddPedContraband(Ped ped, ContrabandType type, string name) { PoliceState.AddContraband(ped, new PedContraband(type, name)); }
        public static void RemovePedContraband(Ped ped, PedContraband contraband) { PoliceState.RemoveContraband(ped, contraband); }
        public static void ClearPedContraband(Ped ped) { PoliceState.ClearContraband(ped); }
        public static List<PedContraband> GetPedContraband(Ped ped) { return PoliceState.ContrabandOf(ped); }
        public static bool IsPedCarryingContraband(Ped ped) { return PoliceState.ContrabandOf(ped).Count > 0; }
        public static bool HasPedBeenFrisked(Ped ped) { return PoliceState.Has(PoliceState.Frisked, ped); }
        public static bool HasPedBeenIdentified(Ped ped) { return PoliceState.Has(PoliceState.Identified, ped); }
        public static void SetPedAsIdentified(Ped ped, bool identified) { PoliceState.Mark(PoliceState.Identified, ped, identified); }
        public static void RandomizeMultiplayerModelAppearance(Ped ped) { if (ped != null) ped.RandomizeVariation(); }

        // ---- cops / suspects ----
        public static bool IsPedACop(Ped ped) { return PoliceState.IsCop(ped); }
        public static void SetPedAsCop(Ped ped) { PoliceState.MakeCop(ped); }
        public static void SetCopIgnoreAmbientCombatControl(Ped ped, bool ignore) { }
        public static bool IsCopBusy(Ped ped, bool includeAmbientScenarios) { return PoliceState.Has(PoliceState.BusyCops, ped); }
        public static void SetCopAsBusy(Ped ped, bool busy) { PoliceState.Mark(PoliceState.BusyCops, ped, busy); }
        public static void SetPedResistanceChance(Ped ped, float chance) { PoliceState.SetResistance(ped, chance); }
        public static bool IsPedArrested(Ped ped) { return PoliceState.Has(PoliceState.Arrested, ped); }
        public static bool IsPedGettingArrested(Ped ped) { return PoliceState.Has(PoliceState.BeingArrested, ped); }
        public static bool IsPedBeingCuffed(Ped ped) { return PoliceState.Has(PoliceState.BeingArrested, ped); }
        public static bool IsPedBeingCuffedByPlayer(Ped ped) { return PoliceState.Has(PoliceState.BeingArrested, ped); }
        public static bool IsPedBeingGrabbed(Ped ped) { return PoliceState.Has(PoliceState.Escorted, ped); }
        public static bool IsPedBeingGrabbedByPlayer(Ped ped) { return PoliceState.Has(PoliceState.Escorted, ped); }
        public static bool IsPedBeingFrisked(Ped ped) { return false; }
        public static bool IsPedBeingFriskedByPlayer(Ped ped) { return false; }
        public static bool IsPedStoppedByPlayer(Ped ped) { return PoliceState.Has(PoliceState.Stopped, ped); }
        public static void SetPedAsStopped(Ped ped, bool stopped) { PoliceState.Mark(PoliceState.Stopped, ped, stopped); }
        public static bool HasPedSurrendered(Ped ped) { return PoliceState.Has(PoliceState.Surrendered, ped); }
        public static bool IsPedInPrison(Ped ped) { return false; }
        public static Ped GetPedArrestingOfficer(Ped ped) { return PoliceState.Has(PoliceState.Arrested, ped) ? Entities.Player : null; }
        public static void SetPedAsArrested(Ped ped) { Interaction.Arrest(ped, true); }
        public static void SetPedAsArrested(Ped ped, bool cuff) { Interaction.Arrest(ped, cuff); }
        public static void SetPedAsArrested(Ped ped, bool cuff, bool arrestedByPlayer) { Interaction.Arrest(ped, cuff); }
        public static void SetPedAsArrested(Ped ped, bool cuff, Ped arrestingOfficer) { Interaction.Arrest(ped, cuff); }
        public static bool ForceClearPedArrestedState(Ped ped, bool keepCuffedTask) { Interaction.Release(ped, !keepCuffedTask); return true; }
        public static bool IsPedCuffedTaskActive(Ped ped) { return ped != null && ped.IsCuffed; }
        public static void SetPedCuffedTask(Ped ped, bool cuffed) { Interaction.SetCuffed(ped, cuffed); }
        public static bool IsPedKneelingTaskActive(Ped ped) { return false; }
        public static void SetPedCantBeArrestedByPlayer(Ped ped, bool value) { PoliceState.Mark(PoliceState.NoArrest, ped, value); }
        public static void SetPedArrestIgnoreGroup(Ped ped, bool value) { }
        public static void SetPedDisableCrimeEvents(Ped ped, bool disable) { }
        public static void RequestSuspectTransport(Ped suspect) { Backup.RequestTransport(suspect); }
        public static bool IsPlayerArresting() { return PoliceState.BeingArrested.Count > 0; }
        public static bool IsPlayerGrabbingAnyPed() { return PoliceState.Escorted.Count > 0; }
        public static LHandle StartPedArrestPed(Ped cop, Ped suspect, bool force) { Interaction.Arrest(suspect, true); return new LHandle(suspect); }

        // ---- pursuits ----
        public static LHandle CreatePursuit() { return PursuitEngine.Create().Handle; }
        public static LHandle GetActivePursuit() { var p = PursuitEngine.Active; return p == null ? null : p.Handle; }
        public static void AddPedToPursuit(LHandle pursuit, Ped ped) { var p = PursuitEngine.Of(pursuit); if (p != null) p.AddSuspect(ped); }
        public static void AddCopToPursuit(LHandle pursuit, Ped cop) { var p = PursuitEngine.Of(pursuit); if (p != null) p.AddCop(cop); }
        public static void RemovePedFromPursuit(Ped ped) { PursuitEngine.RemovePed(ped); }
        public static void ForceEndPursuit(LHandle pursuit) { var p = PursuitEngine.Of(pursuit); if (p != null) p.End("forced"); }
        public static bool IsPursuitStillRunning(LHandle pursuit) { var p = PursuitEngine.Of(pursuit); return p != null && p.Running; }
        public static void SetPursuitIsActiveForPlayer(LHandle pursuit, bool active) { var p = PursuitEngine.Of(pursuit); if (p != null) p.SetActiveForPlayer(active); }
        public static void SetPursuitDisableAIForPed(Ped ped, bool disabled) { PursuitEngine.SetAiDisabled(ped, disabled); }
        public static void SetPursuitDisableAI(LHandle pursuit, bool disabled) { var p = PursuitEngine.Of(pursuit); if (p != null) foreach (Ped s in p.Suspects) PursuitEngine.SetAiDisabled(s, disabled); }
        public static void SetPursuitCopsCanJoin(LHandle pursuit, bool canJoin) { var p = PursuitEngine.Of(pursuit); if (p != null) p.CopsCanJoin = canJoin; }
        public static void SetPursuitAsCalledIn(LHandle pursuit) { SetPursuitAsCalledIn(pursuit, true); }
        public static void SetPursuitAsCalledIn(LHandle pursuit, bool calledIn) { var p = PursuitEngine.Of(pursuit); if (p != null && calledIn) p.CallIn(); }
        public static bool IsPursuitCalledIn(LHandle pursuit) { var p = PursuitEngine.Of(pursuit); return p != null && p.CalledIn; }
        public static void SetPursuitLethalForceForced(LHandle pursuit, bool forced) { var p = PursuitEngine.Of(pursuit); if (p != null) p.Lethal = forced; }
        public static bool IsPursuitLethalForceForced(LHandle pursuit) { var p = PursuitEngine.Of(pursuit); return p != null && p.Lethal; }
        public static bool IsPursuitLethalForcePolicySet(LHandle pursuit) { return IsPursuitLethalForceForced(pursuit); }
        public static void ResetPursuitLethalForceEnabled(LHandle pursuit) { SetPursuitLethalForceForced(pursuit, false); }
        public static void SetPursuitTacticsEnabled(LHandle pursuit, bool enabled) { }
        public static bool IsPursuitTacticsModeEnabled(LHandle pursuit) { return false; }
        public static void SetPursuitTrackingModeEnabled(LHandle pursuit, bool enabled) { }
        public static bool IsPursuitTrackingModeEnabled(LHandle pursuit) { return false; }
        public static void SetPursuitInvestigativeMode(LHandle pursuit, bool active) { }
        public static void SetPursuitExclusiveAgency(LHandle pursuit, string agency) { }
        public static string GetPursuitExclusiveAgencyScriptName(LHandle pursuit) { return null; }
        public static Ped[] GetPursuitPeds(LHandle pursuit) { var p = PursuitEngine.Of(pursuit); return p == null ? new Ped[0] : p.Suspects.ToArray(); }
        public static Ped[] GetPursuitCops(LHandle pursuit) { var p = PursuitEngine.Of(pursuit); return p == null ? new Ped[0] : p.Cops.ToArray(); }
        public static bool IsPedInPursuit(Ped ped) { return PursuitEngine.PursuitOf(ped) != null; }
        public static bool IsPedVisualLost(Ped ped) { var p = PursuitEngine.PursuitOf(ped); return p != null && !p.HasVisual(ped); }
        public static bool IsPedVisualLostLonger(Ped ped) { var p = PursuitEngine.PursuitOf(ped); return p != null && p.LostFor(ped) > 20000; }
        public static uint GetPedTimeUntilEscape(Ped ped) { var p = PursuitEngine.PursuitOf(ped); return p == null ? 0u : (uint)Math.Max(0, 60000 - p.LostFor(ped)); }
        public static PedPursuitAttributes GetPedPursuitAttributes(Ped ped) { return PursuitEngine.AttributesOf(ped); }
        public static int GetPursuitOfficersVisualOnSuspect(Ped suspect) { var p = PursuitEngine.PursuitOf(suspect); return p != null && p.HasVisual(suspect) ? 1 : 0; }
        public static void IncrementPursuitOfficersVisualOnSuspect(Ped suspect) { }
        public static void DecrementPursuitOfficersVisualOnSuspect(Ped suspect) { }

        // ---- pullovers ----
        public static bool IsPlayerPerformingPullover() { return PulloverEngine.Current != null; }
        public static LHandle GetCurrentPullover() { return PulloverEngine.Current == null ? null : PulloverEngine.Current.Handle; }
        public static Ped GetPulloverSuspect(LHandle pullover) { var p = PulloverEngine.Of(pullover); return p == null ? null : p.Driver; }
        public static void ForceEndCurrentPullover() { if (PulloverEngine.Current != null) PulloverEngine.Current.End(false); }
        public static bool CanPedBePulledOver(Ped ped) { return !PoliceState.Has(PoliceState.NoPullover, ped); }
        public static void SetPedCanBePulledOver(Ped ped, bool value) { PoliceState.Mark(PoliceState.NoPullover, ped, !value); }
        public static void RemovePedFromPullover(LHandle pullover, Ped ped, bool clearTasks) { }
        public static LHandle StartPulloverOnParkedVehicle(Vehicle vehicle, bool stopVehicle, bool force) { var p = PulloverEngine.Start(vehicle, true); return p == null ? null : p.Handle; }
        public static void StartTaskParkVehicle(Ped driver, int timeout) { PulloverEngine.Park(driver); }
        public static void StartTaskParkVehicle(Ped driver, int timeout, StartTaskParkVehicleDelegate callback)
        {
            PulloverEngine.Park(driver);
            if (callback == null) return;
            // report once the car has stopped (success) or the timeout ran out, like LSPDFR
            GameFiber.StartNew(() =>
            {
                Vehicle v = driver != null ? driver.CurrentVehicle : null;
                DateTime end = DateTime.UtcNow.AddMilliseconds(timeout > 0 ? timeout : 20000);
                GameFiber.Sleep(1000);
                while (DateTime.UtcNow < end && v != null && v.IsValid() && v.Speed > 0.5f) GameFiber.Yield();
                bool timedOut = DateTime.UtcNow >= end;
                try { callback(null, driver, !timedOut && v != null && v.IsValid(), timedOut); }
                catch (Exception e) { Log.Error("StartTaskParkVehicle callback", e); }
            }, "park vehicle");
        }

        // ---- backup / scanner ----
        public static Vehicle RequestBackup(Vector3 position, EBackupResponseType responseType, EBackupUnitType unitType) { return Backup.Request(position, responseType, unitType, null, false, false, null); }
        public static Vehicle RequestBackup(Vector3 position, EBackupResponseType responseType, EBackupUnitType unitType, string agency) { return Backup.Request(position, responseType, unitType, agency, false, false, null); }
        public static Vehicle RequestBackup(Vector3 position, EBackupResponseType responseType, EBackupUnitType unitType, string agency, bool exactLocation, bool noResponseTask) { return Backup.Request(position, responseType, unitType, agency, exactLocation, noResponseTask, null); }
        public static Vehicle RequestBackup(Vector3 position, EBackupResponseType responseType, EBackupUnitType unitType, string agency, bool exactLocation, bool noResponseTask, int? occupants) { return Backup.Request(position, responseType, unitType, agency, exactLocation, noResponseTask, occupants); }
        public static void PlayScannerAudio(string sound) { Scanner.Play(sound, null); }
        public static void PlayScannerAudio(string sound, bool shortIntro) { Scanner.Play(sound, null); }
        public static void PlayScannerAudioUsingPosition(string sound, Vector3 position) { Scanner.Play(sound, position); }
        public static bool GetIsAudioEngineBusy() { return Scanner.Busy; }
    }
}

namespace LSPD_First_Response.Mod.Callouts
{
    using LSPD_First_Response.Engine.Scripting;
    using LSPD_First_Response.Mod.API;

    public enum CalloutProbability { Always = 0, VeryHigh = 1, High = 2, Medium = 3, Low = 4, VeryLow = 5, Never = 6 }
    public enum CalloutAcceptanceState { None = 0, Pending = 1, Running = 2, Ended = 3 }
    public enum CalloutCreationSource { Normal = 0, Forced = 1 }

    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public class CalloutInfoAttribute : Attribute
    {
        readonly string name;
        readonly CalloutProbability probability;
        public CalloutInfoAttribute(string name, CalloutProbability probability) { this.name = name; this.probability = probability; }
        public string Name { get { return name; } }
        public CalloutProbability CalloutProbability { get { return probability; } }
    }

    public abstract class Callout : ScriptComponent
    {
        public delegate void OnEndEventHandler(object sender);
        public event OnEndEventHandler OnEnd;

        internal readonly LHandle Handle;
        internal readonly List<Blip> AreaBlips = new List<Blip>();
        internal float MinDistance = -1, MaxDistance = -1;
        internal Vector3 MinDistancePos, MaxDistancePos;
        internal bool EndRequested;
        internal string EndReason;
        CalloutAcceptanceState state = CalloutAcceptanceState.None;
        readonly Dictionary<Enum, Action> stateCallbacks = new Dictionary<Enum, Action>();
        Enum scriptState;

        protected Callout() { Handle = new LHandle(this); FriendlyName = GetType().Name; }
        protected Callout(string friendlyName) : this() { FriendlyName = friendlyName; }

        public CalloutAcceptanceState AcceptanceState { get { return state; } internal set { state = value; } }
        public string CalloutMessage { get; protected set; }
        public string CalloutAdvisory { get; protected set; }
        public Vector3 CalloutPosition { get; protected set; }
        public string FriendlyName { get; protected set; }
        public CalloutCreationSource CreationSource { get; internal set; }
        public CalloutInfoAttribute ScriptInfo
        {
            get
            {
                var a = (CalloutInfoAttribute)Attribute.GetCustomAttribute(GetType(), typeof(CalloutInfoAttribute));
                return a ?? new CalloutInfoAttribute(GetType().Name, CalloutProbability.Medium);
            }
        }
        public Enum State
        {
            get { return scriptState; }
            protected set
            {
                scriptState = value;
                Action cb;
                if (value != null && stateCallbacks.TryGetValue(value, out cb) && cb != null) cb();
            }
        }

        public virtual bool OnBeforeCalloutDisplayed() { return true; }
        public virtual void OnCalloutDisplayed() { }
        public virtual bool OnCalloutAccepted() { return true; }
        public virtual void OnCalloutNotAccepted() { ClearAreaBlips(); }
        public virtual void End()
        {
            EndRequested = true;
            ClearAreaBlips();
            var h = OnEnd;
            if (h != null) try { h(this); } catch (Exception e) { Log.Error("Callout.OnEnd", e); }
        }
        public void End(string reason) { EndReason = reason; End(); }
        public override void Process() { }

        internal void ClearAreaBlips() { foreach (Blip b in AreaBlips) if (b.Exists()) b.Delete(); AreaBlips.Clear(); }
        protected void AddMinimumDistanceCheck(float minimumDistance, Vector3 position) { MinDistance = minimumDistance; MinDistancePos = position; }
        protected void AddMaximumDistanceCheck(float maximumDistance, Vector3 position) { MaxDistance = maximumDistance; MaxDistancePos = position; }
        protected void RegisterStateCallback(Enum state, Action callback) { if (state != null) stateCallbacks[state] = callback; }
        protected void ShowCalloutAreaBlipBeforeAccepting(Vector3 position, float size)
        {
            var b = new Blip(position, size);
            b.Color = System.Drawing.Color.FromArgb(255, 200, 80);
            b.Alpha = 0.5f;
            AreaBlips.Add(b);
        }
    }
}
