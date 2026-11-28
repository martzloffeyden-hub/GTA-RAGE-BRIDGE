// Rage Bridge V - Entity / Ped / Vehicle / Object over SHVDN3 natives.
// Wrappers are cached per handle so Metadata and reference equality behave like RPH.
using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq;
using GTA.Native;
using RageBridge;
using Color = System.Drawing.Color;

namespace Rage
{
    public abstract class Entity : ISpatial, IHandleable, IDeletable
    {
        protected readonly int handle;
        protected Entity(int handle) { this.handle = handle; }

        public PoolHandle Handle { get { return new PoolHandle((uint)handle); } }
        internal int H { get { return handle; } }
        public virtual bool IsValid() { return handle != 0 && Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, handle); }
        public bool Exists() { return IsValid(); }

        public Model Model { get { return new Model(Nat.Call<uint>(Hash.GET_ENTITY_MODEL, handle)); } }
        public dynamic Metadata { get { return Entities.MetadataOf(handle); } }

        public Vector3 Position
        {
            get { return Nat.Vec(Hash.GET_ENTITY_COORDS, handle, true); }
            set { Nat.Run(Hash.SET_ENTITY_COORDS, handle, value.X, value.Y, value.Z, false, false, false, false); }
        }
        public void SetPositionWithSnap(Vector3 v)
        {
            Nat.Run(Hash.SET_ENTITY_COORDS, handle, v.X, v.Y, v.Z, false, false, false, true);
            if (this is Vehicle) Nat.Run(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, handle, 5.0f);
        }
        public float Heading
        {
            get { return Nat.Call<float>(Hash.GET_ENTITY_HEADING, handle); }
            set { Nat.Run(Hash.SET_ENTITY_HEADING, handle, value); }
        }
        public float Speed { get { return Nat.Call<float>(Hash.GET_ENTITY_SPEED, handle); } }
        public Vector3 Velocity
        {
            get { return Nat.Vec(Hash.GET_ENTITY_VELOCITY, handle); }
            set { Nat.Run(Hash.SET_ENTITY_VELOCITY, handle, value.X, value.Y, value.Z); }
        }
        public Rotator AngularVelocity
        {
            set { Nat.Run(Hash.SET_ENTITY_ANGULAR_VELOCITY, handle, value.Pitch, value.Roll, value.Yaw); }
        }
        public Rotator Rotation
        {
            get { Vector3 r = Nat.Vec(Hash.GET_ENTITY_ROTATION, handle, 2); return new Rotator(r.X, r.Y, r.Z); }
            set { Nat.Run(Hash.SET_ENTITY_ROTATION, handle, value.Pitch, value.Roll, value.Yaw, 2, true); }
        }
        public Quaternion Orientation { set { Nat.Run(Hash.SET_ENTITY_QUATERNION, handle, value.X, value.Y, value.Z, value.W); } }
        public void SetRotationRoll(float roll) { Rotator r = Rotation; r.Roll = roll; Rotation = r; }
        public void SetRotationPitch(float pitch) { Rotator r = Rotation; r.Pitch = pitch; Rotation = r; }

        public Vector3 ForwardVector { get { return Nat.Vec(Hash.GET_ENTITY_FORWARD_VECTOR, handle); } }
        public Vector3 Direction { get { return ForwardVector; } }
        public Vector3 GetOffsetPosition(Vector3 offset) { return Nat.Vec(Hash.GET_OFFSET_FROM_ENTITY_IN_WORLD_COORDS, handle, offset.X, offset.Y, offset.Z); }
        public Vector3 GetOffsetPositionFront(float d) { return GetOffsetPosition(new Vector3(0, d, 0)); }
        public Vector3 GetOffsetPositionRight(float d) { return GetOffsetPosition(new Vector3(d, 0, 0)); }
        public Vector3 GetOffsetPositionUp(float d) { return GetOffsetPosition(new Vector3(0, 0, d)); }
        public Vector3 GetPositionOffset(Vector3 world) { return Nat.Vec(Hash.GET_OFFSET_FROM_ENTITY_GIVEN_WORLD_COORDS, handle, world.X, world.Y, world.Z); }

        Vector3 Dim(bool max) { Vector3 a, b; Model.GetDimensions(out a, out b); return max ? b : a; }
        public Vector3 FrontPosition { get { return GetOffsetPosition(new Vector3(0, Dim(true).Y, 0)); } }
        public Vector3 RearPosition { get { return GetOffsetPosition(new Vector3(0, Dim(false).Y, 0)); } }
        public Vector3 LeftPosition { get { return GetOffsetPosition(new Vector3(Dim(false).X, 0, 0)); } }
        public Vector3 RightPosition { get { return GetOffsetPosition(new Vector3(Dim(true).X, 0, 0)); } }
        public Vector3 AbovePosition { get { return GetOffsetPosition(new Vector3(0, 0, Dim(true).Z)); } }
        public Vector3 BelowPosition { get { return GetOffsetPosition(new Vector3(0, 0, Dim(false).Z)); } }

        public int GetBoneIndex(string name) { return Nat.Call<int>(Hash.GET_ENTITY_BONE_INDEX_BY_NAME, handle, name); }
        public bool HasBone(string name) { return GetBoneIndex(name) != -1; }
        public Vector3 GetBonePosition(string name) { return Nat.Vec(Hash.GET_WORLD_POSITION_OF_ENTITY_BONE, handle, GetBoneIndex(name)); }

        public bool IsAlive { get { return IsValid() && !Nat.Call<bool>(Hash.IS_ENTITY_DEAD, handle, false); } }
        public bool IsDead { get { return IsValid() && Nat.Call<bool>(Hash.IS_ENTITY_DEAD, handle, false); } }
        public bool IsOnFire
        {
            get { return Nat.Call<bool>(Hash.IS_ENTITY_ON_FIRE, handle); }
            set
            {
                if (!value) { Nat.Run(Hash.STOP_ENTITY_FIRE, handle); return; }
                if (!Safety.IsPlayerOrPlayerVehicle(this)) Nat.Call<int>(Hash.START_ENTITY_FIRE, handle);
            }
        }
        public int Health
        {
            get { return Nat.Call<int>(Hash.GET_ENTITY_HEALTH, handle); }
            set { if (Safety.AllowHealthSet(this, value)) Nat.Run(Hash.SET_ENTITY_HEALTH, handle, value, 0, 0); }
        }
        public int MaxHealth
        {
            get { return Nat.Call<int>(Hash.GET_ENTITY_MAX_HEALTH, handle); }
            set { Nat.Run(Hash.SET_ENTITY_MAX_HEALTH, handle, value); }
        }
        public bool IsInWater { get { return Nat.Call<bool>(Hash.IS_ENTITY_IN_WATER, handle); } }
        public bool IsOnScreen { get { return Nat.Call<bool>(Hash.IS_ENTITY_ON_SCREEN, handle); } }
        public float HeightAboveGround { get { return Nat.Call<float>(Hash.GET_ENTITY_HEIGHT_ABOVE_GROUND, handle); } }
        public bool IsPersistent
        {
            get { return Nat.Call<bool>(Hash.IS_ENTITY_A_MISSION_ENTITY, handle); }
            set
            {
                if (value) Nat.Run(Hash.SET_ENTITY_AS_MISSION_ENTITY, handle, true, true);
                else Dismiss();
            }
        }

        public float DistanceTo(ISpatial s) { return Position.DistanceTo(s); }
        public float DistanceTo(Vector3 v) { return Position.DistanceTo(v); }
        public float DistanceTo2D(ISpatial s) { return s == null ? float.MaxValue : Position.DistanceTo2D(s.Position); }
        public float DistanceTo2D(Vector3 v) { return Position.DistanceTo2D(v); }

        public void AttachTo(Entity target, int boneIndex, Vector3 offset, Rotator rotation)
        {
            if (target == null) return;
            Nat.Run(Hash.ATTACH_ENTITY_TO_ENTITY, handle, target.handle, boneIndex, offset.X, offset.Y, offset.Z, rotation.Pitch, rotation.Roll, rotation.Yaw, false, false, false, false, 2, true, 0);
        }
        public void Detach() { Nat.Run(Hash.DETACH_ENTITY, handle, true, true); }
        public bool IsAttached() { return Nat.Call<bool>(Hash.IS_ENTITY_ATTACHED, handle); }

        public virtual void Delete()
        {
            if (!IsValid() || Safety.IsPlayerOrPlayerVehicle(this)) return;
            Blip b = GetAttachedBlip(); if (b != null) b.Delete();
            Nat.Run(Hash.SET_ENTITY_AS_MISSION_ENTITY, handle, false, true);
            Nat.RunWithHandleRef(Hash.DELETE_ENTITY, handle);
            Entities.Forget(handle);
        }
        public void Dismiss()
        {
            if (!IsValid() || Safety.IsPlayerOrPlayerVehicle(this)) return;
            Nat.RunWithHandleRef(Hash.SET_ENTITY_AS_NO_LONGER_NEEDED, handle);
            Entities.Released(handle);
        }

        public void Face(ISpatial s) { if (s != null) Face(s.Position); }
        public void Face(Vector3 v)
        {
            float h = MathHelper.ConvertDirectionToHeading(v - Position);
            if (this is Ped && !((Ped)this).IsInAnyVehicle(false)) Nat.Run(Hash.TASK_TURN_PED_TO_FACE_COORD, handle, v.X, v.Y, v.Z, 1000);
            else Heading = h;
        }

        public bool CanBeDamaged { set { Nat.Run(Hash.SET_ENTITY_CAN_BE_DAMAGED, handle, value); } }
        public Entity CollisionIgnoredEntity { set { if (value != null) Nat.Run(Hash.SET_ENTITY_NO_COLLISION_ENTITY, handle, value.handle, true); } }
        public bool IsBulletProof { set { Proof(0, value); } }
        public bool IsFireProof { set { Proof(1, value); } }
        public bool IsExplosionProof { set { Proof(2, value); } }
        public bool IsCollisionProof { set { Proof(3, value); } }
        public bool IsMeleeProof { set { Proof(4, value); } }
        // One flag at a time through SHVDN (memory bits): SET_ENTITY_PROOFS would reset the other proofs other mods set.
        void Proof(int which, bool on)
        {
            NativeBridge.RequireScriptThread();
            GTA.Entity e = GTA.Entity.FromHandle(handle);
            if (e == null) return;
            switch (which)
            {
                case 0: e.IsBulletProof = on; break;
                case 1: e.IsFireProof = on; break;
                case 2: e.IsExplosionProof = on; break;
                case 3: e.IsCollisionProof = on; break;
                default: e.IsMeleeProof = on; break;
            }
        }
        public bool IsCollisionEnabled
        {
            get { return !Nat.Call<bool>(Hash.GET_ENTITY_COLLISION_DISABLED, handle); }
            set { Nat.Run(Hash.SET_ENTITY_COLLISION, handle, value, false); }
        }
        public bool IsGravityDisabled { set { Nat.Run(Hash.SET_ENTITY_HAS_GRAVITY, handle, !value); } }
        public bool IsInvincible { set { Nat.Run(Hash.SET_ENTITY_INVINCIBLE, handle, value); } }
        public bool IsPositionFrozen { set { Nat.Run(Hash.FREEZE_ENTITY_POSITION, handle, value); } }
        public bool IsVisible
        {
            get { return Nat.Call<bool>(Hash.IS_ENTITY_VISIBLE, handle); }
            set { Nat.Run(Hash.SET_ENTITY_VISIBLE, handle, value, false); }
        }
        public int Opacity { set { Nat.Run(Hash.SET_ENTITY_ALPHA, handle, value, false); } }

        public Blip AttachBlip() { return new Blip(this); }
        public Blip GetAttachedBlip()
        {
            int b = Nat.Call<int>(Hash.GET_BLIP_FROM_ENTITY, handle);
            return b == 0 ? null : Blip.FromHandle(b);
        }

        public static implicit operator bool(Entity e) { return !ReferenceEquals(e, null) && e.IsValid(); }
        public static bool operator ==(Entity a, Entity b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (ReferenceEquals(a, null) || ReferenceEquals(b, null)) return false;
            return a.handle == b.handle;
        }
        public static bool operator !=(Entity a, Entity b) { return !(a == b); }
        public override bool Equals(object o) { var e = o as Entity; return !ReferenceEquals(e, null) && e.handle == handle; }
        public override int GetHashCode() { return handle; }
        public override string ToString() { return GetType().Name + "#" + handle; }
    }

    public sealed class Ped : Entity
    {
        internal Ped(int h) : base(h) { }
        public Ped() : this(Spawn.RandomPed(Spawn.NearPlayer(), 0f)) { }
        public Ped(Vector3 position) : this(Spawn.RandomPed(position, 0f)) { }
        public Ped(Vector3 position, float heading) : this(Spawn.RandomPed(position, heading)) { }
        public Ped(Model model, Vector3 position, float heading) : this(Spawn.Ped(model, position, heading)) { }

        public override bool IsValid() { return base.IsValid() && Nat.Call<bool>(Hash.IS_ENTITY_A_PED, handle); }

        public Ped Clone() { return Clone(0f); }
        public Ped Clone(float heading)
        {
            int c = Nat.Call<int>(Hash.CLONE_PED, handle, false, false, true);
            Entities.Created(c);
            if (c != 0) Nat.Run(Hash.SET_ENTITY_HEADING, c, heading);
            return Entities.Ped(c);
        }
        public PedInventory Inventory { get { return new PedInventory(this); } }
        public TaskInvoker Tasks { get { return new TaskInvoker(this); } }

        public Ped[] GetNearbyPeds(int max)
        {
            Vector3 me = Position;
            return GTA.World.GetNearbyPeds(Nat.V(me), 60f)
                .Where(p => p.Handle != handle)
                .OrderBy(p => p.Position.DistanceToSquared(Nat.V(me)))
                .Take(Math.Max(0, Math.Min(max, 16)))
                .Select(p => Entities.Ped(p.Handle)).ToArray();
        }
        public Vehicle[] GetNearbyVehicles(int max)
        {
            Vector3 me = Position;
            return GTA.World.GetNearbyVehicles(Nat.V(me), 80f)
                .OrderBy(v => v.Position.DistanceToSquared(Nat.V(me)))
                .Take(Math.Max(0, Math.Min(max, 16)))
                .Select(v => Entities.Vehicle(v.Handle)).ToArray();
        }

        public RelationshipGroup RelationshipGroup
        {
            get { return new RelationshipGroup(Nat.Call<uint>(Hash.GET_PED_RELATIONSHIP_GROUP_HASH, handle)); }
            set { Nat.Run(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, handle, value.Hash); }
        }
        public Vector3 GetBonePosition(PedBoneId bone) { return Nat.Vec(Hash.GET_PED_BONE_COORDS, handle, (int)bone, 0f, 0f, 0f); }
        public int GetBoneIndex(PedBoneId bone) { return Nat.Call<int>(Hash.GET_PED_BONE_INDEX, handle, (int)bone); }

        public Vehicle CurrentVehicle
        {
            get { return Nat.Call<bool>(Hash.IS_PED_IN_ANY_VEHICLE, handle, false) ? Entities.Vehicle(Nat.Call<int>(Hash.GET_VEHICLE_PED_IS_IN, handle, false)) : null; }
        }
        public Vehicle LastVehicle
        {
            get { int v = Nat.Call<int>(Hash.GET_VEHICLE_PED_IS_IN, handle, true); return v == 0 ? null : Entities.Vehicle(v); }
        }
        public int SeatIndex
        {
            get
            {
                Vehicle v = CurrentVehicle; if (v == null) return -2;
                for (int s = -1; s < 16; s++) if (Nat.Call<int>(Hash.GET_PED_IN_VEHICLE_SEAT, v.H, s, false) == handle) return s;
                return -2;
            }
        }
        public bool IsInAnyVehicle(bool atGetIn) { return Nat.Call<bool>(Hash.IS_PED_IN_ANY_VEHICLE, handle, atGetIn); }
        public bool IsInVehicle(Vehicle v, bool atGetIn) { return v != null && Nat.Call<bool>(Hash.IS_PED_IN_VEHICLE, handle, v.H, atGetIn); }
        public bool IsOnFoot { get { return Nat.Call<bool>(Hash.IS_PED_ON_FOOT, handle); } }
        public bool IsAnySpeechPlaying { get { return Nat.Call<bool>(Hash.IS_ANY_SPEECH_PLAYING, handle); } }
        public bool IsCuffed { get { return PoliceState.IsCuffed(handle) || Nat.Call<bool>(Hash.IS_PED_CUFFED, handle); } }
        public bool IsMale { get { return Nat.Call<bool>(Hash.IS_PED_MALE, handle); } }
        public bool IsFemale { get { return !IsMale; } }
        public bool IsHuman { get { return Nat.Call<bool>(Hash.IS_PED_HUMAN, handle); } }
        public bool IsInAnyPoliceVehicle { get { return Nat.Call<bool>(Hash.IS_PED_IN_ANY_POLICE_VEHICLE, handle); } }
        public bool IsPlayer { get { return Nat.Call<bool>(Hash.IS_PED_A_PLAYER, handle); } }
        public bool IsRagdoll { get { return Nat.Call<bool>(Hash.IS_PED_RAGDOLL, handle); } }
        public bool IsShooting { get { return Nat.Call<bool>(Hash.IS_PED_SHOOTING, handle); } }
        public bool IsInCover { get { return Nat.Call<bool>(Hash.IS_PED_IN_COVER, handle, false); } }
        public bool IsFleeing { get { return Nat.Call<bool>(Hash.IS_PED_FLEEING, handle); } }
        public bool IsInCombat { get { return Nat.Call<bool>(Hash.IS_PED_IN_COMBAT, handle, 0); } }
        public int Armor
        {
            get { return Nat.Call<int>(Hash.GET_PED_ARMOUR, handle); }
            set { Nat.Run(Hash.SET_PED_ARMOUR, handle, value); }
        }

        public void Kill() { if (!IsPlayer) Nat.Run(Hash.SET_ENTITY_HEALTH, handle, 0, 0, 0); }
        public void Resurrect() { Nat.Run(Hash.RESURRECT_PED, handle); Nat.Run(Hash.CLEAR_PED_TASKS_IMMEDIATELY, handle); }
        public void PlayAmbientSpeech(string speech) { PlayAmbientSpeech(speech, false); }
        public void PlayAmbientSpeech(string speech, bool force)
        {
            Nat.Run(Hash.PLAY_PED_AMBIENT_SPEECH_NATIVE, handle, speech, force ? "SPEECH_PARAMS_FORCE" : "SPEECH_PARAMS_STANDARD", 0);
        }
        public void ResetVariation() { Nat.Run(Hash.SET_PED_DEFAULT_COMPONENT_VARIATION, handle); }
        public void SetVariation(int component, int drawable, int texture) { Nat.Run(Hash.SET_PED_COMPONENT_VARIATION, handle, component, drawable, texture, 0); }
        public void RandomizeVariation() { Nat.Run(Hash.SET_PED_RANDOM_COMPONENT_VARIATION, handle, 0); }
        public void WarpIntoVehicle(Vehicle v, int seat) { if (v != null) Nat.Run(Hash.SET_PED_INTO_VEHICLE, handle, v.H, seat); }

        public int Accuracy { set { Nat.Run(Hash.SET_PED_ACCURACY, handle, value); } }
        public bool BlockPermanentEvents { set { Nat.Run(Hash.SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, handle, value); } }
        public bool CanRagdoll { set { Nat.Run(Hash.SET_PED_CAN_RAGDOLL, handle, value); } }
        public bool CanAttackFriendlies { set { Nat.Run(Hash.SET_CAN_ATTACK_FRIENDLY, handle, value, false); } }
        public DecisionMaker DecisionMaker { set { Nat.Run(Hash.SET_DECISION_MAKER, handle, value.Hash); } }
        public bool KeepTasks { set { Nat.Run(Hash.SET_PED_KEEP_TASK, handle, value); } }
        public int Money { set { Nat.Run(Hash.SET_PED_MONEY, handle, value); } }
        public bool StaysInVehiclesWhenJacked { set { Nat.Run(Hash.SET_PED_STAY_IN_VEHICLE_WHEN_JACKED, handle, value); } }
        public AnimationSet? MovementAnimationSet
        {
            set
            {
                if (value.HasValue) { value.Value.LoadAndWait(); Nat.Run(Hash.SET_PED_MOVEMENT_CLIPSET, handle, value.Value.Name, 0.25f); }
                else Nat.Run(Hash.RESET_PED_MOVEMENT_CLIPSET, handle, 0.25f);
            }
        }
    }

    public sealed class Vehicle : Entity
    {
        internal Vehicle(int h) : base(h) { }
        public Vehicle(Model model, Vector3 position) : this(Spawn.Vehicle(model, position, 0f)) { }
        public Vehicle(Model model, Vector3 position, float heading) : this(Spawn.Vehicle(model, position, heading)) { }

        public override bool IsValid() { return base.IsValid() && Nat.Call<bool>(Hash.IS_ENTITY_A_VEHICLE, handle); }

        public Ped CreateRandomDriver()
        {
            int p = Nat.Call<int>(Hash.CREATE_RANDOM_PED_AS_DRIVER, handle, true);
            Entities.Created(p);
            return p == 0 ? null : Entities.Ped(p);
        }
        public Ped GetPedOnSeat(int seat) { int p = Nat.Call<int>(Hash.GET_PED_IN_VEHICLE_SEAT, handle, seat, false); return p == 0 ? null : Entities.Ped(p); }
        public Ped Driver { get { return GetPedOnSeat(-1); } }
        public int PassengerCapacity { get { return Nat.Call<int>(Hash.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS, handle); } }
        public Ped[] Passengers
        {
            get { var l = new List<Ped>(); for (int s = 0; s < PassengerCapacity; s++) { Ped p = GetPedOnSeat(s); if (p != null) l.Add(p); } return l.ToArray(); }
        }
        public Ped[] Occupants
        {
            get { var l = new List<Ped>(); Ped d = Driver; if (d != null) l.Add(d); l.AddRange(Passengers); return l.ToArray(); }
        }
        public bool HasDriver { get { return Driver != null; } }
        public bool HasOccupants { get { return Occupants.Length > 0; } }
        public bool HasPassengers { get { return Passengers.Length > 0; } }
        public bool IsSeatFree(int seat) { return Nat.Call<bool>(Hash.IS_VEHICLE_SEAT_FREE, handle, seat, false); }
        public int? GetFreeSeatIndex() { return IsSeatFree(-1) ? -1 : GetFreePassengerSeatIndex(); }
        public int? GetFreePassengerSeatIndex()
        {
            for (int s = 0; s < PassengerCapacity; s++) if (IsSeatFree(s)) return s;
            return null;
        }

        public VehicleDoorPropertyWrapper Doors { get { return new VehicleDoorPropertyWrapper(this); } }
        public VehicleDoor[] GetDoors()
        {
            var l = new List<VehicleDoor>();
            for (int i = 0; i < 6; i++) if (Nat.Call<bool>(Hash.GET_IS_DOOR_VALID, handle, i)) l.Add(new VehicleDoor(this, i));
            return l.ToArray();
        }
        public VehicleWindowPropertyWrapper Windows { get { return new VehicleWindowPropertyWrapper(this); } }

        public VehicleClass Class { get { return (VehicleClass)Nat.Call<int>(Hash.GET_VEHICLE_CLASS, handle); } }
        public bool HasTowArm { get { uint m = Model.Hash; return m == Nat.Joaat("towtruck") || m == Nat.Joaat("towtruck2"); } }
        public bool IsDriveable { get { return Nat.Call<bool>(Hash.IS_VEHICLE_DRIVEABLE, handle, false); } }
        public bool IsOnAllWheels { get { return Nat.Call<bool>(Hash.IS_VEHICLE_ON_ALL_WHEELS, handle); } }
        public bool IsStopped { get { return Nat.Call<bool>(Hash.IS_VEHICLE_STOPPED, handle); } }
        public bool IsPoliceVehicle { get { return Palette.IsPoliceModel(Model.Hash) || Class == VehicleClass.Emergency && !Palette.IsMedicalOrFire(Model.Hash); } }
        public bool IsCar { get { return Nat.Call<bool>(Hash.IS_THIS_MODEL_A_CAR, Model.Hash); } }
        public bool IsBike { get { return Nat.Call<bool>(Hash.IS_THIS_MODEL_A_BIKE, Model.Hash); } }
        public bool IsHelicopter { get { return Nat.Call<bool>(Hash.IS_THIS_MODEL_A_HELI, Model.Hash); } }
        public bool IsPlane { get { return Nat.Call<bool>(Hash.IS_THIS_MODEL_A_PLANE, Model.Hash); } }
        public bool IsBoat { get { return Nat.Call<bool>(Hash.IS_THIS_MODEL_A_BOAT, Model.Hash); } }
        public bool IsSirenOn
        {
            get { return Nat.Call<bool>(Hash.IS_VEHICLE_SIREN_ON, handle); }
            set { Nat.Run(Hash.SET_VEHICLE_SIREN, handle, value); }
        }
        public bool IsSirenSilent
        {
            get { object v; return Entities.Flags(handle).TryGetValue("silent", out v) && (bool)v; }
            set { Entities.Flags(handle)["silent"] = value; Nat.Run(Hash.SET_VEHICLE_HAS_MUTED_SIRENS, handle, value); }
        }
        public bool IsStolen
        {
            get { return Nat.Call<bool>(Hash.IS_VEHICLE_STOLEN, handle); }
            set { Nat.Run(Hash.SET_VEHICLE_IS_STOLEN, handle, value); }
        }
        public float EngineHealth
        {
            get { return Nat.Call<float>(Hash.GET_VEHICLE_ENGINE_HEALTH, handle); }
            // negative engine/tank health sets the car on fire: never with the player inside
            set { Nat.Run(Hash.SET_VEHICLE_ENGINE_HEALTH, handle, Safety.PlayerInside(this) ? Math.Max(1f, value) : value); }
        }
        public float FuelTankHealth
        {
            get { return Nat.Call<float>(Hash.GET_VEHICLE_PETROL_TANK_HEALTH, handle); }
            set { Nat.Run(Hash.SET_VEHICLE_PETROL_TANK_HEALTH, handle, Safety.PlayerInside(this) ? Math.Max(1f, value) : value); }
        }
        public float TopSpeed
        {
            get { return Nat.Call<float>(Hash.GET_VEHICLE_ESTIMATED_MAX_SPEED, handle); }
            set
            {
                float baseSpeed = Nat.Call<float>(Hash.GET_VEHICLE_MODEL_ESTIMATED_MAX_SPEED, Model.Hash);
                if (baseSpeed > 1f) Nat.Run(Hash.MODIFY_VEHICLE_TOP_SPEED, handle, (value / baseSpeed - 1f) * 100f);
            }
        }
        public float DriveForce { set { Nat.Run(Hash.SET_VEHICLE_CHEAT_POWER_INCREASE, handle, Math.Max(0.1f, value / 0.3f)); } }
        public float FuelLevel
        {
            get { return GTA.Entity.FromHandle(handle) is GTA.Vehicle ? ((GTA.Vehicle)GTA.Entity.FromHandle(handle)).FuelLevel : 0f; }
            set { var v = GTA.Entity.FromHandle(handle) as GTA.Vehicle; if (v != null) v.FuelLevel = value; }
        }
        public float DirtLevel
        {
            get { return Nat.Call<float>(Hash.GET_VEHICLE_DIRT_LEVEL, handle); }
            set { Nat.Run(Hash.SET_VEHICLE_DIRT_LEVEL, handle, value); }
        }
        public byte NumberOfGears { set { var v = GTA.Entity.FromHandle(handle) as GTA.Vehicle; if (v != null) v.HighGear = value; } }
        public float SteeringAngle { set { var v = GTA.Entity.FromHandle(handle) as GTA.Vehicle; if (v != null) v.SteeringAngle = value; } }
        public float SteeringScale { set { var v = GTA.Entity.FromHandle(handle) as GTA.Vehicle; if (v != null) v.SteeringScale = value; } }
        public float VerticalFlightPhase { set { Nat.Run(Hash.SET_VEHICLE_FLIGHT_NOZZLE_POSITION_IMMEDIATE, handle, value); } }
        public float DesiredVerticalFlightPhase { set { Nat.Run(Hash.SET_VEHICLE_FLIGHT_NOZZLE_POSITION, handle, value); } }
        public bool CanTiresBurst { set { Nat.Run(Hash.SET_VEHICLE_TYRES_CAN_BURST, handle, value); } }
        public bool IsDeformationEnabled { set { Nat.Run(Hash.SET_VEHICLE_CAN_BE_VISIBLY_DAMAGED, handle, value); } }
        public bool IsEngineOn
        {
            get { return Nat.Call<bool>(Hash.GET_IS_VEHICLE_ENGINE_RUNNING, handle); }
            set { Nat.Run(Hash.SET_VEHICLE_ENGINE_ON, handle, value, true, true); }
        }
        public string LicensePlate
        {
            get { return (Nat.Call<string>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT, handle) ?? "").Trim(); }
            set { Nat.Run(Hash.SET_VEHICLE_NUMBER_PLATE_TEXT, handle, value ?? ""); }
        }
        public LicensePlateStyle LicensePlateStyle
        {
            get { return (LicensePlateStyle)Nat.Call<int>(Hash.GET_VEHICLE_NUMBER_PLATE_TEXT_INDEX, handle); }
            set { Nat.Run(Hash.SET_VEHICLE_NUMBER_PLATE_TEXT_INDEX, handle, (int)value); }
        }
        public VehicleLockStatus LockStatus
        {
            get { return (VehicleLockStatus)Nat.Call<int>(Hash.GET_VEHICLE_DOOR_LOCK_STATUS, handle); }
            set { Nat.Run(Hash.SET_VEHICLE_DOORS_LOCKED, handle, (int)value); }
        }
        public VehicleConvertibleRoofState ConvertibleRoofState
        {
            get { return (VehicleConvertibleRoofState)Nat.Call<int>(Hash.GET_CONVERTIBLE_ROOF_STATE, handle); }
            set
            {
                if (value == VehicleConvertibleRoofState.Lowered || value == VehicleConvertibleRoofState.Lowering) Nat.Run(Hash.LOWER_CONVERTIBLE_ROOF, handle, value == VehicleConvertibleRoofState.Lowered);
                else Nat.Run(Hash.RAISE_CONVERTIBLE_ROOF, handle, value == VehicleConvertibleRoofState.Raised);
            }
        }
        public TimeSpan AlarmTimeLeft
        {
            set { if (value.TotalMilliseconds > 0) { Nat.Run(Hash.SET_VEHICLE_ALARM, handle, true); Nat.Run(Hash.START_VEHICLE_ALARM, handle); } }
        }

        public Color PrimaryColor
        {
            get { return ReadColor(true); }
            set { Nat.Run(Hash.SET_VEHICLE_CUSTOM_PRIMARY_COLOUR, handle, (int)value.R, (int)value.G, (int)value.B); }
        }
        public Color SecondaryColor
        {
            get { return ReadColor(false); }
            set { Nat.Run(Hash.SET_VEHICLE_CUSTOM_SECONDARY_COLOUR, handle, (int)value.R, (int)value.G, (int)value.B); }
        }
        public Color PearlescentColor { set { SetExtra(Palette.NearestPaint(value), -1); } }
        public Color RimColor { set { SetExtra(-1, Palette.NearestPaint(value)); } }
        void SetExtra(int pearl, int rim)
        {
            var a = new OutputArgument(); var b = new OutputArgument();
            Nat.Run(Hash.GET_VEHICLE_EXTRA_COLOURS, handle, a, b);
            Nat.Run(Hash.SET_VEHICLE_EXTRA_COLOURS, handle, pearl >= 0 ? pearl : a.GetResult<int>(), rim >= 0 ? rim : b.GetResult<int>());
        }
        Color ReadColor(bool primary)
        {
            bool custom = Nat.Call<bool>(primary ? Hash.GET_IS_VEHICLE_PRIMARY_COLOUR_CUSTOM : Hash.GET_IS_VEHICLE_SECONDARY_COLOUR_CUSTOM, handle);
            if (custom)
            {
                var r = new OutputArgument(); var g = new OutputArgument(); var b = new OutputArgument();
                Nat.Run(primary ? Hash.GET_VEHICLE_CUSTOM_PRIMARY_COLOUR : Hash.GET_VEHICLE_CUSTOM_SECONDARY_COLOUR, handle, r, g, b);
                return Color.FromArgb(r.GetResult<int>(), g.GetResult<int>(), b.GetResult<int>());
            }
            var p = new OutputArgument(); var s = new OutputArgument();
            Nat.Run(Hash.GET_VEHICLE_COLOURS, handle, p, s);
            return Palette.PaintToColor(primary ? p.GetResult<int>() : s.GetResult<int>());
        }

        public void Deform(Vector3 offset, float radius, float amount) { Nat.Run(Hash.SET_VEHICLE_DAMAGE, handle, offset.X, offset.Y, offset.Z, amount * 100f, radius, true); }
        public void Explode() { Explode(false); }
        public void Explode(bool instant)
        {
            // inside or standing next to it, a blast would kill the player: disable the car instead
            if (Safety.PlayerInside(this) || Safety.PlayerWithin(this, 12f)) { Nat.Run(Hash.SET_VEHICLE_ENGINE_HEALTH, handle, 0f); return; }
            Nat.Run(Hash.EXPLODE_VEHICLE, handle, true, false);
        }
        public void Repair() { Nat.Run(Hash.SET_VEHICLE_FIXED, handle); Nat.Run(Hash.SET_VEHICLE_DEFORMATION_FIXED, handle); }
        public void Wash() { DirtLevel = 0f; }
        public void TowVehicle(Vehicle v, bool rear) { if (v != null) Nat.Run(Hash.ATTACH_VEHICLE_TO_TOW_TRUCK, handle, v.H, rear, 0f, 0f, 0f); }
        public void SetIndicatorLights(bool left, bool right)
        {
            Nat.Run(Hash.SET_VEHICLE_INDICATOR_LIGHTS, handle, 1, left);
            Nat.Run(Hash.SET_VEHICLE_INDICATOR_LIGHTS, handle, 0, right);
        }
    }

    public sealed class Object : Entity
    {
        internal Object(int h) : base(h) { }
        public Object(Model model, Vector3 position) : this(Spawn.Prop(model, position, 0f)) { }
        public Object(Model model, Vector3 position, float heading) : this(Spawn.Prop(model, position, heading)) { }
        public override bool IsValid() { return base.IsValid() && Nat.Call<bool>(Hash.IS_ENTITY_AN_OBJECT, handle); }
    }

    public sealed class VehicleDoor
    {
        readonly Vehicle v; readonly int index;
        internal VehicleDoor(Vehicle v, int index) { this.v = v; this.index = index; }
        public int Index { get { return index; } }
        public bool IsValid() { return v != null && v.IsValid() && Nat.Call<bool>(Hash.GET_IS_DOOR_VALID, v.H, index); }
        public bool IsOpen { get { return Nat.Call<float>(Hash.GET_VEHICLE_DOOR_ANGLE_RATIO, v.H, index) > 0.05f; } }
        public void Open(bool instant) { Nat.Run(Hash.SET_VEHICLE_DOOR_OPEN, v.H, index, false, instant); }
        public void Close(bool instant) { Nat.Run(Hash.SET_VEHICLE_DOOR_SHUT, v.H, index, instant); }
        public void BreakOff() { Nat.Run(Hash.SET_VEHICLE_DOOR_BROKEN, v.H, index, false); }
    }

    public sealed class VehicleWindow
    {
        readonly Vehicle v; readonly int index;
        internal VehicleWindow(Vehicle v, int index) { this.v = v; this.index = index; }
        public void RollDown() { Nat.Run(Hash.ROLL_DOWN_WINDOW, v.H, index); }
        public void RollUp() { Nat.Run(Hash.ROLL_UP_WINDOW, v.H, index); }
        public void Smash() { Nat.Run(Hash.SMASH_VEHICLE_WINDOW, v.H, index); }
    }

    public struct VehicleDoorPropertyWrapper
    {
        readonly Vehicle v;
        internal VehicleDoorPropertyWrapper(Vehicle v) { this.v = v; }
        public VehicleDoor this[int i] { get { return new VehicleDoor(v, i); } }
    }

    public struct VehicleWindowPropertyWrapper
    {
        readonly Vehicle v;
        internal VehicleWindowPropertyWrapper(Vehicle v) { this.v = v; }
        public VehicleWindow this[int i] { get { return new VehicleWindow(v, i); } }
    }
}
