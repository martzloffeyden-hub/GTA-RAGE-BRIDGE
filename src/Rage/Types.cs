// Rage Bridge V - handle, model and enum types of the RPH API surface used by installed plugins.
// Enum values are the game's own native values (plugins pass them straight to natives); only GetEntitiesFlags is
// 64-bit, which tools/EnumWidth confirmed from the plugins' IL (conv.i8 before every call).
using System;
using GTA.Native;
using RageBridge;

// RPH declares EntityExtensions in the global namespace (plugins' TypeRef has no namespace).
public static class EntityExtensions
{
    public static bool Exists(this Rage.IHandleable h) { return h != null && h.IsValid(); }
}

namespace Rage
{
    public interface IHandleable
    {
        PoolHandle Handle { get; }
        bool IsValid();
    }

    public interface IDeletable { void Delete(); }

    public struct PoolHandle
    {
        readonly uint value;
        public PoolHandle(uint v) { value = v; }
        public uint Value { get { return value; } }
        public static implicit operator uint(PoolHandle h) { return h.value; }
        public static implicit operator PoolHandle(uint v) { return new PoolHandle(v); }
        public override string ToString() { return value.ToString(); }
    }

    namespace Exceptions
    {
        public class InvalidHandleableException : Exception
        {
            public InvalidHandleableException(IHandleable h) : base("Operation is not valid because the specified " + (h == null ? "object" : h.GetType().Name) + " is invalid.") { }
        }
    }

    public struct Model
    {
        readonly uint hash;
        readonly string name;
        public Model(string name) { this.name = name; hash = Nat.Joaat(name); }
        public Model(uint hash) { this.hash = hash; name = null; }
        public static implicit operator Model(string name) { return new Model(name); }
        public static implicit operator Model(uint hash) { return new Model(hash); }

        public uint Hash { get { return hash; } }
        public string Name { get { return name ?? ("0x" + hash.ToString("X8")); } }
        public bool IsInCdImage { get { return Nat.Call<bool>(GTA.Native.Hash.IS_MODEL_IN_CDIMAGE, hash); } }
        public bool IsValid { get { return Nat.Call<bool>(GTA.Native.Hash.IS_MODEL_VALID, hash); } }
        public bool IsLoaded { get { return Nat.Call<bool>(GTA.Native.Hash.HAS_MODEL_LOADED, hash); } }
        public bool IsPed { get { return Nat.Call<bool>(GTA.Native.Hash.IS_MODEL_A_PED, hash); } }
        public bool IsVehicle { get { return Nat.Call<bool>(GTA.Native.Hash.IS_MODEL_A_VEHICLE, hash); } }
        public bool IsEmergencyVehicle { get { return IsVehicle && Nat.Call<int>(GTA.Native.Hash.GET_VEHICLE_CLASS_FROM_NAME, hash) == 18; } }
        public void Load() { Nat.LoadModel(hash, 5000); }
        public bool LoadAndWait() { return Nat.LoadModel(hash, 5000); }
        public void Dismiss() { Nat.Run(GTA.Native.Hash.SET_MODEL_AS_NO_LONGER_NEEDED, hash); }
        public void GetDimensions(out Vector3 min, out Vector3 max)
        {
            var a = new OutputArgument(); var b = new OutputArgument();
            Nat.Run(GTA.Native.Hash.GET_MODEL_DIMENSIONS, hash, a, b);
            min = Nat.R(a.GetResult<GTA.Math.Vector3>()); max = Nat.R(b.GetResult<GTA.Math.Vector3>());
        }
        public Vector3 Dimensions { get { Vector3 a, b; GetDimensions(out a, out b); return b - a; } }
        public static bool operator ==(Model a, Model b) { return a.hash == b.hash; }
        public static bool operator !=(Model a, Model b) { return a.hash != b.hash; }
        public override bool Equals(object o) { return o is Model && ((Model)o).hash == hash; }
        public override int GetHashCode() { return (int)hash; }
        public override string ToString() { return Name; }
    }

    public struct AnimationDictionary
    {
        readonly string name;
        public AnimationDictionary(string name) { this.name = name; }
        public static implicit operator AnimationDictionary(string name) { return new AnimationDictionary(name); }
        public static implicit operator string(AnimationDictionary d) { return d.name; }
        public string Name { get { return name; } }
        public bool IsLoaded { get { return Nat.Call<bool>(GTA.Native.Hash.HAS_ANIM_DICT_LOADED, name); } }
        public void LoadAndWait()
        {
            Nat.Run(GTA.Native.Hash.REQUEST_ANIM_DICT, name);
            DateTime end = DateTime.UtcNow.AddSeconds(5);
            while (!IsLoaded && DateTime.UtcNow < end) { GameFiber.Yield(); Nat.Run(GTA.Native.Hash.REQUEST_ANIM_DICT, name); }
        }
        public override string ToString() { return name; }
    }

    public struct AnimationSet
    {
        readonly string name;
        public AnimationSet(string name) { this.name = name; }
        public static implicit operator AnimationSet(string name) { return new AnimationSet(name); }
        public string Name { get { return name; } }
        public bool IsLoaded { get { return Nat.Call<bool>(GTA.Native.Hash.HAS_ANIM_SET_LOADED, name); } }
        public void LoadAndWait()
        {
            Nat.Run(GTA.Native.Hash.REQUEST_ANIM_SET, name);
            DateTime end = DateTime.UtcNow.AddSeconds(5);
            while (!IsLoaded && DateTime.UtcNow < end) { GameFiber.Yield(); Nat.Run(GTA.Native.Hash.REQUEST_ANIM_SET, name); }
        }
        public override string ToString() { return name; }
    }

    public struct WeaponAsset
    {
        readonly uint hash;
        public WeaponAsset(string name) { hash = Nat.Joaat(name); }
        public WeaponAsset(uint hash) { this.hash = hash; }
        public static implicit operator WeaponAsset(string name) { return new WeaponAsset(name); }
        public static implicit operator WeaponAsset(WeaponHash h) { return new WeaponAsset((uint)h); }
        public uint Hash { get { return hash; } }
        public bool IsValid { get { return Nat.Call<bool>(GTA.Native.Hash.IS_WEAPON_VALID, hash); } }
    }

    public struct RelationshipGroup
    {
        readonly uint hash;
        readonly string name;
        public RelationshipGroup(string name)
        {
            this.name = name; hash = Nat.Joaat(name);
            if (!Nat.Call<bool>(GTA.Native.Hash.DOES_RELATIONSHIP_GROUP_EXIST, hash))
            {
                var o = new OutputArgument();
                Nat.Run(GTA.Native.Hash.ADD_RELATIONSHIP_GROUP, name, o);
            }
        }
        public RelationshipGroup(uint hash) { this.hash = hash; name = null; }
        public static implicit operator RelationshipGroup(string name) { return new RelationshipGroup(name); }
        public uint Hash { get { return hash; } }
        public string Name { get { return name ?? ("0x" + hash.ToString("X8")); } }

        public static RelationshipGroup Player { get { return new RelationshipGroup(Nat.Joaat("PLAYER")); } }
        public static RelationshipGroup Cop { get { return new RelationshipGroup(Nat.Joaat("COP")); } }
        public static RelationshipGroup Army { get { return new RelationshipGroup(Nat.Joaat("ARMY")); } }
        public static RelationshipGroup Medic { get { return new RelationshipGroup(Nat.Joaat("MEDIC")); } }
        public static RelationshipGroup Fireman { get { return new RelationshipGroup(Nat.Joaat("FIREMAN")); } }
        public static RelationshipGroup Security { get { return new RelationshipGroup(Nat.Joaat("SECURITY_GUARD")); } }

        public void SetRelationshipWith(RelationshipGroup other, Relationship r)
        {
            Nat.Run(GTA.Native.Hash.SET_RELATIONSHIP_BETWEEN_GROUPS, (int)r, hash, other.hash);
        }
        public Relationship GetRelationshipWith(RelationshipGroup other)
        {
            return (Relationship)Nat.Call<int>(GTA.Native.Hash.GET_RELATIONSHIP_BETWEEN_GROUPS, hash, other.hash);
        }
        public static bool operator ==(RelationshipGroup a, RelationshipGroup b) { return a.hash == b.hash; }
        public static bool operator !=(RelationshipGroup a, RelationshipGroup b) { return a.hash != b.hash; }
        public override bool Equals(object o) { return o is RelationshipGroup && ((RelationshipGroup)o).hash == hash; }
        public override int GetHashCode() { return (int)hash; }
        public override string ToString() { return Name; }
    }

    public struct DecisionMaker
    {
        readonly uint hash;
        public DecisionMaker(uint hash) { this.hash = hash; }
        public DecisionMaker(string name) { hash = Nat.Joaat(name); }
        public uint Hash { get { return hash; } }
    }

    // ---- enums: native values ----
    [Flags] public enum AnimationFlags { None = 0, Loop = 1, StayInEndFrame = 2, UpperBodyOnly = 16, SecondaryTask = 32, RagdollOnCollision = 4194304 }
    public enum BlipSprite { Destination = 1, Enemy = 270, PoliceStation = 60, PoliceOfficer = 0, PoliceCar = 56, Waypoint = 8, Hospital = 61, Helicopter = 43 }
    [Flags] public enum ControllerButtons { None = 0, DPadUp = 1, DPadDown = 2, DPadLeft = 4, DPadRight = 8, Start = 16, Back = 32, LeftThumb = 64, RightThumb = 128, LeftShoulder = 256, RightShoulder = 512, A = 4096, B = 8192, X = 16384, Y = 32768 }
    [Flags] public enum EnterVehicleFlags { None = 0, ResumeIfInterupted = 1, WarpToEntryPoint = 2, JackAnyone = 8, WarpIn = 16, DontJackAnyone = 256 }
    public enum FiringPattern : uint { FullAutomatic = 0xC6EE6B4C, BurstFire = 0xD6FF6D61, SingleShot = 0x5D60E4E0 }
    public enum GameControl { Sprint = 21, Jump = 22, Enter = 23, Attack = 24, Aim = 25, LookBehind = 26, Context = 51, ContextSecondary = 52, VehicleHorn = 86, Cover = 44, Reload = 45, FrontendAccept = 201, FrontendCancel = 202, VehicleExit = 75, CharacterWheel = 19 }
    [Flags] public enum GetEntitiesFlags : ulong { None = 0, ConsiderGroundVehicles = 1, ConsiderAllVehicles = 255, ConsiderHumanPeds = 256, ConsiderAnimalPeds = 512, ConsiderAllPeds = 768, ConsiderAllObjects = 1024, ExcludePlayerPed = 65536, ExcludePlayerVehicle = 131072 }
    [Flags] public enum LeaveVehicleFlags { None = 0, WarpOut = 16, LeaveDoorOpen = 256, BailOut = 4096, DontCloseDoor = 256 }
    public enum LicensePlateStyle { BlueOnWhite1 = 0, YellowOnBlack = 1, YellowOnBlue = 2, BlueOnWhite2 = 3, BlueOnWhite3 = 4, NorthYankton = 5 }
    public enum PedBoneId { Head = 31086, Neck = 39317, Spine = 24816, LeftHand = 18905, RightHand = 57005, LeftFoot = 14201, RightFoot = 52301, Pelvis = 11816 }
    public enum Relationship { Companion = 0, Respect = 1, Like = 2, Neutral = 3, Dislike = 4, Hate = 5, Pedestrians = 255 }
    // GET_SCRIPT_TASK_STATUS values: LSPDFR's own IL compares Task.Status with 2 and 7, 686Callouts with 1.
    public enum TaskStatus { None = -1, Preparing = 0, InProgress = 1, Interrupted = 2, NoTask = 7 }
    public enum VehicleClass { Compact = 0, Sedan = 1, SUV = 2, Coupe = 3, Muscle = 4, SportClassic = 5, Sport = 6, Super = 7, Motorcycle = 8, OffRoad = 9, Industrial = 10, Utility = 11, Van = 12, Cycle = 13, Boat = 14, Helicopter = 15, Plane = 16, Service = 17, Emergency = 18, Military = 19, Commercial = 20, Rail = 21 }
    public enum VehicleConvertibleRoofState { Raised = 0, Lowering = 1, Lowered = 2, Raising = 3 }
    [Flags] public enum VehicleDrivingFlags : uint { None = 0, FollowTraffic = 1, YieldToPeds = 2, DriveAroundVehicles = 4, DriveAroundObjects = 32, DriveAroundPeds = 16, AllowWrongWay = 512, AllowMedianCrossing = 4194304, IgnorePathFinding = 16777216, Normal = 786603, Emergency = 2883621 }
    public enum VehicleLockStatus { None = 0, Unlocked = 1, Locked = 2, LockedForPlayer = 3, StickPlayerInside = 4, CanBeBrokenInto = 7, CanBeBrokenIntoPersist = 8, CannotBeTriedToEnter = 10 }
    public enum VehicleManeuver { Wait = 1, ReverseLeft = 3, HandBrakeLeft = 4, HandBrakeRight = 5, HandBrakeStraight = 6, GoForwardLeft = 7, GoForwardRight = 8, GoForwardStraightBraking = 9, Reverse = 22, BurnOut = 23, SwerveLeft = 26, SwerveRight = 27, GoForwardStraight = 32 }
    public enum WeaponHash : uint { Unarmed = 0xA2719263, Pistol = 0x1B06D571, CombatPistol = 0x5EF9FEC4, StunGun = 0x3656C8C1, Nightstick = 0x678B81B1, Flashlight = 0x8BB05FD7, PumpShotgun = 0x1D073A89, CarbineRifle = 0x83BF0278, AssaultRifle = 0xBFEFFF6D, SMG = 0x2BE6766B, MicroSMG = 0x13532244, Knife = 0x99B507EA, FireExtinguisher = 0x060EC506, Molotov = 0x24B17070 }
    public enum RadioStation { Off = 255 }
    public enum SpeechModifier { Standard = 0 }
    [Flags] public enum VehicleIndicatorLightsStatus { Off = 0, LeftOnly = 1, RightOnly = 2, Both = 3 }
}
