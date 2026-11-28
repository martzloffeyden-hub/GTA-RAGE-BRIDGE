// Rage Bridge V - ped tasks. Each TaskInvoker call issues the matching TASK_* native and returns a Task that
// tracks it through GET_SCRIPT_TASK_STATUS (hash of "SCRIPT_" + native name), which is what RPH's Task wraps.
using System;
using GTA.Native;
using RageBridge;

namespace Rage
{
    public class Task
    {
        readonly Ped ped;
        readonly uint scriptTask;
        internal Task(Ped ped, string nativeName) { this.ped = ped; scriptTask = Nat.Joaat("SCRIPT_" + nativeName); }

        public static Task GetTask(Ped ped, string name)
        {
            if (ped == null) return null;
            string n = name.StartsWith("SCRIPT_", StringComparison.OrdinalIgnoreCase) ? name.Substring(7) : name;
            return new Task(ped, n.ToUpperInvariant());
        }

        public Ped Ped { get { return ped; } }
        public TaskStatus Status
        {
            get { return ped == null || !ped.IsValid() ? TaskStatus.NoTask : (TaskStatus)Nat.Call<int>(Hash.GET_SCRIPT_TASK_STATUS, ped.H, scriptTask); }
        }
        public bool IsActive { get { TaskStatus s = Status; return s == TaskStatus.InProgress || s == TaskStatus.Preparing; } }

        public void WaitForCompletion() { WaitForCompletion(-1); }
        public void WaitForCompletion(int timeout)
        {
            DateTime end = timeout < 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMilliseconds(timeout);
            GameFiber.Yield(); // let the task start before polling, like RPH
            while (IsActive && DateTime.UtcNow < end) GameFiber.Yield();
        }
        public void WaitForStatus(TaskStatus status) { WaitForStatus(status, -1); }
        public void WaitForStatus(TaskStatus status, int timeout)
        {
            DateTime end = timeout < 0 ? DateTime.MaxValue : DateTime.UtcNow.AddMilliseconds(timeout);
            while (Status != status && DateTime.UtcNow < end && ped != null && ped.IsValid()) GameFiber.Yield();
        }
    }

    public sealed class AnimationTask : Task
    {
        readonly string dict, anim;
        internal AnimationTask(Ped ped, string dict, string anim) : base(ped, "TASK_PLAY_ANIM") { this.dict = dict; this.anim = anim; }
        public bool IsPlaying { get { return Ped != null && Nat.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, Ped.H, dict, anim, 3); } }
        public float CurrentTime
        {
            get { return Nat.Call<float>(Hash.GET_ENTITY_ANIM_CURRENT_TIME, Ped.H, dict, anim); }
            set { Nat.Run(Hash.SET_ENTITY_ANIM_CURRENT_TIME, Ped.H, dict, anim, value); }
        }
        public float Speed { set { Nat.Run(Hash.SET_ENTITY_ANIM_SPEED, Ped.H, dict, anim, value); } }
    }

    public sealed class TaskInvoker
    {
        readonly Ped ped;
        internal TaskInvoker(Ped ped) { this.ped = ped; }
        int H { get { return ped.H; } }
        Task T(string native) { var t = new Task(ped, native); Entities.Flags(H)["task"] = t; return t; }

        public TaskStatus CurrentTaskStatus
        {
            get { object t; return Entities.Flags(H).TryGetValue("task", out t) ? ((Task)t).Status : TaskStatus.NoTask; }
        }
        public Task CurrentTask { get { object t; return Entities.Flags(H).TryGetValue("task", out t) ? (Task)t : null; } }

        // Allowed on the player too: plugins clear the animations (radio, cuffing) they played on the player.
        public void Clear() { if (Valid()) Nat.Run(Hash.CLEAR_PED_TASKS, H); }
        public void ClearImmediately() { if (Valid()) Nat.Run(Hash.CLEAR_PED_TASKS_IMMEDIATELY, H); }
        public void ClearSecondary() { if (Valid()) Nat.Run(Hash.CLEAR_PED_SECONDARY_TASK, H); }
        bool Valid() { return ped != null && ped.IsValid(); }

        public AnimationTask PlayAnimation(AnimationDictionary dict, string name, float blendIn, AnimationFlags flags)
        {
            return PlayAnimation(dict, name, blendIn, -blendIn, -1, flags);
        }
        public AnimationTask PlayAnimation(AnimationDictionary dict, string name, float blendIn, float blendOut, int duration, AnimationFlags flags)
        {
            dict.LoadAndWait();
            // RPH passes blend speeds straight to the native (plugins use 8f / 1f / 4f like game scripts do).
            Nat.Run(Hash.TASK_PLAY_ANIM, H, dict.Name, name, blendIn, blendOut, duration, (int)flags, 0f, false, false, false);
            var t = new AnimationTask(ped, dict.Name, name);
            Entities.Flags(H)["task"] = t;
            return t;
        }
        public Task AimWeaponAt(Entity target, int ms) { if (target != null) Nat.Run(Hash.TASK_AIM_GUN_AT_ENTITY, H, target.H, ms, false); return T("TASK_AIM_GUN_AT_ENTITY"); }
        public Task AimWeaponAt(Vector3 pos, int ms) { Nat.Run(Hash.TASK_AIM_GUN_AT_COORD, H, pos.X, pos.Y, pos.Z, ms, false, false); return T("TASK_AIM_GUN_AT_COORD"); }
        public Task ChaseWithGroundVehicle(Ped target) { if (target != null) Nat.Run(Hash.TASK_VEHICLE_CHASE, H, target.H); return T("TASK_VEHICLE_CHASE"); }
        public Task Cower(int ms) { Nat.Run(Hash.TASK_COWER, H, ms); return T("TASK_COWER"); }
        public Task CruiseWithVehicle(float speed) { return CruiseWithVehicle(ped.CurrentVehicle, speed, VehicleDrivingFlags.Normal); }
        public Task CruiseWithVehicle(float speed, VehicleDrivingFlags flags) { return CruiseWithVehicle(ped.CurrentVehicle, speed, flags); }
        public Task CruiseWithVehicle(Vehicle v, float speed, VehicleDrivingFlags flags)
        {
            if (v != null) Nat.Run(Hash.TASK_VEHICLE_DRIVE_WANDER, H, v.H, speed, (int)flags);
            return T("TASK_VEHICLE_DRIVE_WANDER");
        }
        public Task DriveToPosition(Vector3 pos, float speed, VehicleDrivingFlags flags) { return DriveToPosition(ped.CurrentVehicle, pos, speed, flags, 5f); }
        public Task DriveToPosition(Vector3 pos, float speed, VehicleDrivingFlags flags, float acceptedDistance) { return DriveToPosition(ped.CurrentVehicle, pos, speed, flags, acceptedDistance); }
        public Task DriveToPosition(Vehicle v, Vector3 pos, float speed, VehicleDrivingFlags flags, float acceptedDistance)
        {
            if (v != null) Nat.Run(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE, H, v.H, pos.X, pos.Y, pos.Z, speed, (int)flags, acceptedDistance);
            return T("TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE");
        }
        public Task EnterVehicle(Vehicle v, int seat) { return EnterVehicle(v, seat, -1, 1f, EnterVehicleFlags.None); }
        public Task EnterVehicle(Vehicle v, int seat, int timeout) { return EnterVehicle(v, seat, timeout, 1f, EnterVehicleFlags.None); }
        public Task EnterVehicle(Vehicle v, int seat, float speed) { return EnterVehicle(v, seat, -1, speed, EnterVehicleFlags.None); }
        public Task EnterVehicle(Vehicle v, int seat, int timeout, EnterVehicleFlags flags) { return EnterVehicle(v, seat, timeout, 1f, flags); }
        public Task EnterVehicle(Vehicle v, int seat, int timeout, float speed, EnterVehicleFlags flags)
        {
            if (v != null) Nat.Run(Hash.TASK_ENTER_VEHICLE, H, v.H, timeout, seat, speed, (int)flags, 0);
            return T("TASK_ENTER_VEHICLE");
        }
        public Task FightAgainst(Ped target) { return FightAgainst(target, -1); }
        public Task FightAgainst(Ped target, int ms) { if (target != null) Nat.Run(Hash.TASK_COMBAT_PED, H, target.H, 0, 16); return T("TASK_COMBAT_PED"); }
        public Task FightAgainstClosestHatedTarget(float radius) { return FightAgainstClosestHatedTarget(radius, -1); }
        public Task FightAgainstClosestHatedTarget(float radius, int ms) { Nat.Run(Hash.TASK_COMBAT_HATED_TARGETS_AROUND_PED, H, radius, 0); return T("TASK_COMBAT_HATED_TARGETS_AROUND_PED"); }
        public Task FireWeaponAt(Entity target, int ms, FiringPattern pattern)
        {
            if (target != null) Nat.Run(Hash.TASK_SHOOT_AT_ENTITY, H, target.H, ms, (uint)pattern);
            return T("TASK_SHOOT_AT_ENTITY");
        }
        public Task FireWeaponAt(Vector3 pos, int ms, FiringPattern pattern) { Nat.Run(Hash.TASK_SHOOT_AT_COORD, H, pos.X, pos.Y, pos.Z, ms, (uint)pattern); return T("TASK_SHOOT_AT_COORD"); }
        public Task Flee(Ped from, float distance, int ms) { if (from != null) Nat.Run(Hash.TASK_SMART_FLEE_PED, H, from.H, distance, ms, false, false); return T("TASK_SMART_FLEE_PED"); }
        public Task Flee(Vector3 from, float distance, int ms) { Nat.Run(Hash.TASK_SMART_FLEE_COORD, H, from.X, from.Y, from.Z, distance, ms, false, false); return T("TASK_SMART_FLEE_COORD"); }
        public Task FollowNavigationMeshToPosition(Vector3 pos, float heading, float speed) { return FollowNavigationMeshToPosition(pos, heading, speed, 0.5f, -1); }
        public Task FollowNavigationMeshToPosition(Vector3 pos, float heading, float speed, float distanceToSlide) { return FollowNavigationMeshToPosition(pos, heading, speed, distanceToSlide, -1); }
        public Task FollowNavigationMeshToPosition(Vector3 pos, float heading, float speed, float distanceToSlide, int timeout)
        {
            Nat.Run(Hash.TASK_FOLLOW_NAV_MESH_TO_COORD, H, pos.X, pos.Y, pos.Z, speed, timeout, distanceToSlide, 0, heading);
            return T("TASK_FOLLOW_NAV_MESH_TO_COORD");
        }
        public Task FollowToOffsetFromEntity(Entity target, Vector3 offset)
        {
            if (target != null) Nat.Run(Hash.TASK_FOLLOW_TO_OFFSET_OF_ENTITY, H, target.H, offset.X, offset.Y, offset.Z, 2f, -1, 1f, true);
            return T("TASK_FOLLOW_TO_OFFSET_OF_ENTITY");
        }
        public Task GoStraightToPosition(Vector3 pos, float speed, float heading, float distanceToSlide, int timeout)
        {
            Nat.Run(Hash.TASK_GO_STRAIGHT_TO_COORD, H, pos.X, pos.Y, pos.Z, speed, timeout, heading, distanceToSlide);
            return T("TASK_GO_STRAIGHT_TO_COORD");
        }
        public Task LandPlane(Vector3 runwayStart, Vector3 runwayEnd)
        {
            Vehicle v = ped.CurrentVehicle;
            if (v != null) Nat.Run(Hash.TASK_PLANE_LAND, H, v.H, runwayStart.X, runwayStart.Y, runwayStart.Z, runwayEnd.X, runwayEnd.Y, runwayEnd.Z);
            return T("TASK_PLANE_LAND");
        }
        public Task LeaveVehicle(LeaveVehicleFlags flags)
        {
            Vehicle v = ped.CurrentVehicle;
            if (v != null) Nat.Run(Hash.TASK_LEAVE_VEHICLE, H, v.H, (int)flags);
            return T("TASK_LEAVE_VEHICLE");
        }
        public Task LeaveVehicle(Vehicle v, LeaveVehicleFlags flags) { if (v != null) Nat.Run(Hash.TASK_LEAVE_VEHICLE, H, v.H, (int)flags); return T("TASK_LEAVE_VEHICLE"); }
        public Task PerformDrivingManeuver(VehicleManeuver m) { return PerformDrivingManeuver(ped.CurrentVehicle, m, -1); }
        public Task PerformDrivingManeuver(Vehicle v, VehicleManeuver m, int ms)
        {
            if (v != null) Nat.Run(Hash.TASK_VEHICLE_TEMP_ACTION, H, v.H, (int)m, ms);
            return T("TASK_VEHICLE_TEMP_ACTION");
        }
        public Task PutHandsUp(int ms, Ped facing) { Nat.Run(Hash.TASK_HANDS_UP, H, ms, facing == null ? 0 : facing.H, -1, false); return T("TASK_HANDS_UP"); }
        public Task ReactAndFlee(Ped from) { if (from != null) Nat.Run(Hash.TASK_REACT_AND_FLEE_PED, H, from.H); return T("TASK_REACT_AND_FLEE_PED"); }
        public Task StandStill(int ms) { Nat.Run(Hash.TASK_STAND_STILL, H, ms); return T("TASK_STAND_STILL"); }
        public Task Wander() { Nat.Run(Hash.TASK_WANDER_STANDARD, H, 10f, 10); return T("TASK_WANDER_STANDARD"); }
        public Task GoToOffsetFromEntity(Entity target, float distance, float angle, float speed)
        {
            if (target != null) Nat.Run(Hash.TASK_GOTO_ENTITY_OFFSET, H, target.H, -1, distance, angle, speed, 0);
            return T("TASK_GOTO_ENTITY_OFFSET");
        }
        public Task TurnToFace(Entity target, int ms) { if (target != null) Nat.Run(Hash.TASK_TURN_PED_TO_FACE_ENTITY, H, target.H, ms); return T("TASK_TURN_PED_TO_FACE_ENTITY"); }
        public Task UseScenario(string scenario) { Nat.Run(Hash.TASK_START_SCENARIO_IN_PLACE, H, scenario, 0, true); return T("TASK_START_SCENARIO_IN_PLACE"); }
    }
}
