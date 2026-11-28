// Entity bookkeeping for the bridge: wrapper cache, per-entity metadata, spawning, cleanup and player safety.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Dynamic;
using System.Linq;
using GTA.Native;

namespace RageBridge
{
    public static class Entities
    {
        static readonly Dictionary<int, Rage.Entity> cache = new Dictionary<int, Rage.Entity>();
        static readonly Dictionary<int, ExpandoObject> meta = new Dictionary<int, ExpandoObject>();
        static readonly Dictionary<int, Dictionary<string, object>> flags = new Dictionary<int, Dictionary<string, object>>();
        // Entities spawned through the bridge (plugins + engine): released on unload so nothing leaks persistent.
        static readonly HashSet<int> created = new HashSet<int>();

        public static Rage.Entity From(int h)
        {
            if (h == 0) return null;
            int type = Nat.Call<int>(Hash.GET_ENTITY_TYPE, h);
            Rage.Entity e;
            if (cache.TryGetValue(h, out e))
            {
                // the game recycles handles: a cached Ped wrapper must not answer for a new vehicle
                bool same = (type == 1 && e is Rage.Ped) || (type == 2 && e is Rage.Vehicle) || (type == 3 && e is Rage.Object);
                if (same || type == 0) return e;
                Forget(h);
            }
            switch (type)
            {
                case 1: e = new Rage.Ped(h); break;
                case 2: e = new Rage.Vehicle(h); break;
                case 3: e = new Rage.Object(h); break;
                default: return null;
            }
            cache[h] = e;
            return e;
        }
        public static Rage.Ped Ped(int h) { return From(h) as Rage.Ped; }
        public static Rage.Vehicle Vehicle(int h) { return From(h) as Rage.Vehicle; }
        public static Rage.Object Prop(int h) { return From(h) as Rage.Object; }
        public static Rage.Ped Player { get { return Ped(Nat.Call<int>(Hash.PLAYER_PED_ID)); } }

        public static dynamic MetadataOf(int h)
        {
            ExpandoObject m;
            if (!meta.TryGetValue(h, out m)) meta[h] = m = new ExpandoObject();
            return m;
        }
        public static Dictionary<string, object> Flags(int h)
        {
            Dictionary<string, object> f;
            if (!flags.TryGetValue(h, out f)) flags[h] = f = new Dictionary<string, object>();
            return f;
        }
        public static void Created(int h) { if (h != 0) created.Add(h); }
        public static void Released(int h) { created.Remove(h); }
        public static void Forget(int h)
        {
            created.Remove(h); cache.Remove(h); meta.Remove(h); flags.Remove(h);
            PoliceState.ForgetHandle(h); // a recycled handle must not inherit "arrested/cuffed" flags
        }

        // Called every few seconds: drop wrappers of entities the game already deleted.
        public static void Prune()
        {
            var dead = cache.Keys.Where(h => !Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, h)).ToList();
            foreach (int h in dead) Forget(h);
        }

        public static void ReleaseAll()
        {
            foreach (int h in created.ToList())
            {
                if (!Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, h)) continue;
                try { Nat.RunWithHandleRef(Hash.SET_ENTITY_AS_NO_LONGER_NEEDED, h); } catch { }
            }
            created.Clear();
        }
        public static int CreatedCount { get { return created.Count; } }
    }

    public static class Spawn
    {
        public static Rage.Vector3 NearPlayer()
        {
            Rage.Ped p = Entities.Player;
            return p == null ? Rage.Vector3.Zero : p.GetOffsetPositionFront(3f);
        }

        public static int Ped(Rage.Model model, Rage.Vector3 pos, float heading)
        {
            if (!Nat.LoadModel(model.Hash, 6000)) { Log.Write("Ped model failed to load: " + model.Name); return 0; }
            int h = Nat.Call<int>(Hash.CREATE_PED, 26, model.Hash, pos.X, pos.Y, pos.Z, heading, false, true);
            Nat.Run(Hash.SET_MODEL_AS_NO_LONGER_NEEDED, model.Hash);
            Track(h);
            return h;
        }

        public static int RandomPed(Rage.Vector3 pos, float heading)
        {
            int h = Nat.Call<int>(Hash.CREATE_RANDOM_PED, pos.X, pos.Y, pos.Z);
            if (h != 0) Nat.Run(Hash.SET_ENTITY_HEADING, h, heading);
            Track(h);
            return h;
        }

        public static int Vehicle(Rage.Model model, Rage.Vector3 pos, float heading)
        {
            if (!Nat.LoadModel(model.Hash, 6000)) { Log.Write("Vehicle model failed to load: " + model.Name); return 0; }
            int h = Nat.Call<int>(Hash.CREATE_VEHICLE, model.Hash, pos.X, pos.Y, pos.Z, heading, false, true, false);
            Nat.Run(Hash.SET_MODEL_AS_NO_LONGER_NEEDED, model.Hash);
            if (h != 0) Nat.Run(Hash.SET_VEHICLE_NEEDS_TO_BE_HOTWIRED, h, false);
            Track(h);
            return h;
        }

        public static int Prop(Rage.Model model, Rage.Vector3 pos, float heading)
        {
            if (!Nat.LoadModel(model.Hash, 6000)) { Log.Write("Prop model failed to load: " + model.Name); return 0; }
            int h = Nat.Call<int>(Hash.CREATE_OBJECT, model.Hash, pos.X, pos.Y, pos.Z, false, true, false);
            if (h != 0) Nat.Run(Hash.SET_ENTITY_HEADING, h, heading);
            Nat.Run(Hash.SET_MODEL_AS_NO_LONGER_NEEDED, model.Hash);
            Track(h);
            return h;
        }

        static void Track(int h)
        {
            if (h == 0) return;
            Nat.Run(Hash.SET_ENTITY_AS_MISSION_ENTITY, h, true, true);
            Entities.Created(h);
        }
    }

    // User rule: plugin hazards must never kill the player. Callouts may fight back with guns (that is policing),
    // but scripted kills, explosions of the player's car and fire/explosion damage during callouts are blocked.
    public static class Safety
    {
        public static int PlayerHandle { get { return Nat.Call<int>(Hash.PLAYER_PED_ID); } }

        public static bool IsPlayerOrPlayerVehicle(Rage.Entity e)
        {
            int p = PlayerHandle;
            if (e.H == p) return true;
            return Nat.Call<bool>(Hash.IS_PED_IN_ANY_VEHICLE, p, false) && Nat.Call<int>(Hash.GET_VEHICLE_PED_IS_IN, p, false) == e.H;
        }

        public static bool PlayerInside(Rage.Vehicle v)
        {
            int p = PlayerHandle;
            return Nat.Call<bool>(Hash.IS_PED_IN_VEHICLE, p, v.H, false);
        }

        public static bool AllowHealthSet(Rage.Entity e, int value)
        {
            if (!IsPlayerOrPlayerVehicle(e)) return true;
            return value > 100; // never let a plugin zero or near-zero the player's (or the player's car) health
        }

        public static bool PlayerWithin(Rage.Entity e, float meters)
        {
            int p = PlayerHandle;
            return Nat.Call<GTA.Math.Vector3>(Hash.GET_ENTITY_COORDS, p, true).DistanceToSquared(Nat.Call<GTA.Math.Vector3>(Hash.GET_ENTITY_COORDS, e.H, true)) < meters * meters;
        }

        // Shield pattern shared with the user's other mods: set proofs only while a callout runs, and clear only
        // what we set.
        // Fire + explosion proofs only (bullets stay real: suspects can still fight). Each flag is set through SHVDN
        // one bit at a time and restored to the value it had before, so other mods' proofs (Menyoo...) survive.
        static bool shielded;
        static int shieldedPed, shieldedCar;
        static bool pedFire, pedBlast, carFire, carBlast;
        public static void Shield(bool on)
        {
            int p = PlayerHandle;
            int car = Nat.Call<bool>(Hash.IS_PED_IN_ANY_VEHICLE, p, false) ? Nat.Call<int>(Hash.GET_VEHICLE_PED_IS_IN, p, false) : 0;
            if (!on) { Unshield(); return; }
            if (shielded && car == shieldedCar && p == shieldedPed) return;
            Unshield();
            GTA.Entity pe = GTA.Entity.FromHandle(p);
            if (pe != null) { pedFire = pe.IsFireProof; pedBlast = pe.IsExplosionProof; pe.IsFireProof = true; pe.IsExplosionProof = true; }
            GTA.Entity ce = car != 0 ? GTA.Entity.FromHandle(car) : null;
            if (ce != null) { carFire = ce.IsFireProof; carBlast = ce.IsExplosionProof; ce.IsFireProof = true; ce.IsExplosionProof = true; }
            shielded = true; shieldedPed = p; shieldedCar = ce != null ? car : 0;
        }
        static void Unshield()
        {
            if (!shielded) return;
            if (Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, shieldedPed))
            { GTA.Entity pe = GTA.Entity.FromHandle(shieldedPed); if (pe != null) { pe.IsFireProof = pedFire; pe.IsExplosionProof = pedBlast; } }
            if (shieldedCar != 0 && Nat.Call<bool>(Hash.DOES_ENTITY_EXIST, shieldedCar))
            { GTA.Entity ce = GTA.Entity.FromHandle(shieldedCar); if (ce != null) { ce.IsFireProof = carFire; ce.IsExplosionProof = carBlast; } }
            shielded = false; shieldedPed = 0; shieldedCar = 0;
        }
    }

    public static class Palette
    {
        static readonly HashSet<uint> police = new HashSet<uint>(new[] {
            "police", "police2", "police3", "police4", "policeb", "policet", "polmav", "sheriff", "sheriff2", "fbi", "fbi2",
            "pranger", "riot", "riot2", "policeold1", "policeold2", "predator", "lguard", "pbus" }.Select(Nat.Joaat));
        static readonly HashSet<uint> medicFire = new HashSet<uint>(new[] { "ambulance", "firetruk", "lguard" }.Select(Nat.Joaat));
        public static bool IsPoliceModel(uint m) { return police.Contains(m) && !medicFire.Contains(m); }
        public static bool IsMedicalOrFire(uint m) { return medicFire.Contains(m); }

        // A few GTA paint indices with their colours: enough to describe a car ("a red Sultan") and to pick
        // the nearest paint when a plugin sets pearlescent/rim colour by RGB.
        static readonly int[] paintIdx = { 0, 4, 12, 27, 28, 29, 38, 49, 53, 55, 64, 70, 88, 89, 92, 104, 111, 120, 135, 137, 145 };
        static readonly Color[] paintRgb = {
            Color.FromArgb(13,17,22), Color.FromArgb(153,157,160), Color.FromArgb(28,30,33), Color.FromArgb(192,14,26),
            Color.FromArgb(218,25,24), Color.FromArgb(182,17,27), Color.FromArgb(247,134,22), Color.FromArgb(19,36,40),
            Color.FromArgb(21,92,45), Color.FromArgb(91,165,7), Color.FromArgb(14,49,109), Color.FromArgb(11,156,241),
            Color.FromArgb(254,207,12), Color.FromArgb(253,214,64), Color.FromArgb(159,190,8), Color.FromArgb(81,58,30),
            Color.FromArgb(255,255,246), Color.FromArgb(132,149,156), Color.FromArgb(242,31,153), Color.FromArgb(223,88,145),
            Color.FromArgb(97,45,170) };
        public static int NearestPaint(Color c)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < paintRgb.Length; i++)
            {
                double d = Math.Pow(c.R - paintRgb[i].R, 2) + Math.Pow(c.G - paintRgb[i].G, 2) + Math.Pow(c.B - paintRgb[i].B, 2);
                if (d < bd) { bd = d; best = i; }
            }
            return paintIdx[best];
        }
        public static Color PaintToColor(int paint)
        {
            for (int i = 0; i < paintIdx.Length; i++) if (paintIdx[i] == paint) return paintRgb[i];
            // Unknown index: derive a plausible colour from SHVDN's VehicleColor name ("MetallicRed" -> Red).
            string name = Enum.GetName(typeof(GTA.VehicleColor), paint) ?? "";
            foreach (string k in new[] { "Black", "White", "Red", "Blue", "Green", "Yellow", "Orange", "Purple", "Pink", "Brown", "Gold", "Silver", "Grey", "Gray", "Beige", "Bronze" })
                if (name.Contains(k)) return Color.FromName(k == "Grey" ? "Gray" : k);
            return Color.Gray;
        }
        public static string ColorName(Color c)
        {
            string[] names = { "Black", "Silver", "Grey", "Red", "Red", "Red", "Orange", "Green", "Green", "Green", "Blue", "Blue", "Yellow", "Yellow", "Green", "Brown", "White", "Silver", "Pink", "Pink", "Purple" };
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < paintRgb.Length; i++)
            {
                double d = Math.Pow(c.R - paintRgb[i].R, 2) + Math.Pow(c.G - paintRgb[i].G, 2) + Math.Pow(c.B - paintRgb[i].B, 2);
                if (d < bd) { bd = d; best = i; }
            }
            return names[best];
        }
    }
}
