// Rage Bridge V - Blip, inventory and weapon types.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GTA.Native;
using RageBridge;
using Color = System.Drawing.Color;

namespace Rage
{
    public sealed class Blip : ISpatial, IHandleable, IDeletable
    {
        readonly int handle;
        string name;
        static readonly Dictionary<int, Blip> cache = new Dictionary<int, Blip>();

        Blip(int h) { handle = h; if (h != 0) cache[h] = this; }
        internal static Blip FromHandle(int h)
        {
            Blip b;
            if (cache.TryGetValue(h, out b) && b.IsValid()) return b;
            return new Blip(h); // new or recycled handle: fresh wrapper, no stale name
        }
        public Blip(Entity e) : this(e == null ? 0 : Nat.Call<int>(Hash.ADD_BLIP_FOR_ENTITY, e.H)) { BlipRegistry.Add(handle); }
        public Blip(Vector3 position) : this(Nat.Call<int>(Hash.ADD_BLIP_FOR_COORD, position.X, position.Y, position.Z)) { BlipRegistry.Add(handle); }
        public Blip(Vector3 position, float radius) : this(Nat.Call<int>(Hash.ADD_BLIP_FOR_RADIUS, position.X, position.Y, position.Z, radius)) { BlipRegistry.Add(handle); }

        public PoolHandle Handle { get { return new PoolHandle((uint)handle); } }
        public bool IsValid() { return handle != 0 && Nat.Call<bool>(Hash.DOES_BLIP_EXIST, handle); }
        public bool Exists() { return IsValid(); }

        public BlipSprite Sprite
        {
            get { return (BlipSprite)Nat.Call<int>(Hash.GET_BLIP_SPRITE, handle); }
            set { Nat.Run(Hash.SET_BLIP_SPRITE, handle, (int)value); if (name != null) Name = name; }
        }
        public Entity Entity { get { int e = Nat.Call<int>(Hash.GET_BLIP_INFO_ID_ENTITY_INDEX, handle); return Entities.From(e); } }
        public Vector3 Position
        {
            get { return Nat.Vec(Hash.GET_BLIP_COORDS, handle); }
            set { Nat.Run(Hash.SET_BLIP_COORDS, handle, value.X, value.Y, value.Z); }
        }
        public float Alpha
        {
            get { return Nat.Call<int>(Hash.GET_BLIP_ALPHA, handle) / 255f; }
            set { Nat.Run(Hash.SET_BLIP_ALPHA, handle, (int)(Math.Max(0f, Math.Min(1f, value)) * 255)); }
        }
        public string Name
        {
            get { return name ?? ""; }
            set
            {
                name = value;
                Nat.Run(Hash.BEGIN_TEXT_COMMAND_SET_BLIP_NAME, "STRING");
                Nat.TextComponent(value);
                Nat.Run(Hash.END_TEXT_COMMAND_SET_BLIP_NAME, handle);
            }
        }
        public int Angle { set { Nat.Run(Hash.SET_BLIP_ROTATION, handle, value); } }
        public Color Color { set { Nat.Run(Hash.SET_BLIP_COLOUR, handle, BlipRegistry.NearestBlipColour(value)); } }
        public bool IsRouteEnabled { set { Nat.Run(Hash.SET_BLIP_ROUTE, handle, value); } }
        public Color RouteColor { set { Nat.Run(Hash.SET_BLIP_ROUTE_COLOUR, handle, BlipRegistry.NearestBlipColour(value)); } }
        public void EnableRoute(Color c) { IsRouteEnabled = true; RouteColor = c; }
        public void DisableRoute() { IsRouteEnabled = false; }
        public int Order { set { Nat.Run(Hash.SET_BLIP_PRIORITY, handle, value); } }
        public float Scale { set { Nat.Run(Hash.SET_BLIP_SCALE, handle, value); } }
        public bool IsFriendly { set { Nat.Run(Hash.SET_BLIP_AS_FRIENDLY, handle, value); } }
        public void Flash(int interval, int duration)
        {
            Nat.Run(Hash.SET_BLIP_FLASHES, handle, true);
            Nat.Run(Hash.SET_BLIP_FLASH_INTERVAL, handle, interval);
            if (duration > 0) Nat.Run(Hash.SET_BLIP_FLASH_TIMER, handle, duration);
        }
        public void StopFlashing() { Nat.Run(Hash.SET_BLIP_FLASHES, handle, false); }
        public float DistanceTo(ISpatial s) { return s == null ? float.MaxValue : Position.DistanceTo(s.Position); }
        public float DistanceTo(Vector3 v) { return Position.DistanceTo(v); }

        public void Delete()
        {
            if (!IsValid()) return;
            Nat.RunWithHandleRef(Hash.REMOVE_BLIP, handle);
            cache.Remove(handle);
            BlipRegistry.Remove(handle);
        }

        public static implicit operator bool(Blip b) { return !ReferenceEquals(b, null) && b.IsValid(); }
        public static bool operator ==(Blip a, Blip b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (ReferenceEquals(a, null) || ReferenceEquals(b, null)) return false;
            return a.handle == b.handle;
        }
        public static bool operator !=(Blip a, Blip b) { return !(a == b); }
        public override bool Equals(object o) { var b = o as Blip; return !ReferenceEquals(b, null) && b.handle == handle; }
        public override int GetHashCode() { return handle; }
    }

    public sealed class WeaponDescriptor
    {
        readonly Ped owner;
        readonly uint hash;
        internal WeaponDescriptor(Ped owner, uint hash) { this.owner = owner; this.hash = hash; }
        public WeaponHash Hash { get { return (WeaponHash)hash; } }
        public WeaponAsset Asset { get { return new WeaponAsset(hash); } }
        public short Ammo
        {
            get { return owner == null ? (short)0 : (short)Math.Min(short.MaxValue, Nat.Call<int>(GTA.Native.Hash.GET_AMMO_IN_PED_WEAPON, owner.H, hash)); }
            set { if (owner != null) Nat.Run(GTA.Native.Hash.SET_PED_AMMO, owner.H, hash, (int)value, false); }
        }
        public static implicit operator WeaponDescriptor(WeaponAsset a) { return new WeaponDescriptor(null, a.Hash); }
        public static implicit operator WeaponDescriptor(WeaponHash h) { return new WeaponDescriptor(null, (uint)h); }
        public static implicit operator WeaponDescriptor(string name) { return new WeaponDescriptor(null, Nat.Joaat(name)); }
        public override string ToString() { return ((WeaponHash)hash).ToString(); }
    }

    public sealed class WeaponDescriptorCollection : IEnumerable<WeaponDescriptor>
    {
        readonly Ped owner;
        internal WeaponDescriptorCollection(Ped owner) { this.owner = owner; }
        // One snapshot per ped per frame: "for (i < Weapons.Count) Weapons[i]" would otherwise cost ~100 natives per access.
        static readonly Dictionary<int, KeyValuePair<int, List<WeaponDescriptor>>> snap = new Dictionary<int, KeyValuePair<int, List<WeaponDescriptor>>>();
        static readonly Array allWeapons = Enum.GetValues(typeof(GTA.WeaponHash));
        List<WeaponDescriptor> Current()
        {
            KeyValuePair<int, List<WeaponDescriptor>> s;
            if (snap.TryGetValue(owner.H, out s) && s.Key == Input.Frame) return s.Value;
            var l = new List<WeaponDescriptor>();
            foreach (GTA.WeaponHash h in allWeapons)
                if ((uint)h != (uint)WeaponHash.Unarmed && Nat.Call<bool>(GTA.Native.Hash.HAS_PED_GOT_WEAPON, owner.H, (uint)h, false)) l.Add(new WeaponDescriptor(owner, (uint)h));
            if (snap.Count > 128) snap.Clear();
            snap[owner.H] = new KeyValuePair<int, List<WeaponDescriptor>>(Input.Frame, l);
            return l;
        }
        void Changed() { snap.Remove(owner.H); }
        public int Count { get { return Current().Count; } }
        public WeaponDescriptor this[int i] { get { return Current()[i]; } }
        public bool Contains(WeaponAsset a) { return Nat.Call<bool>(GTA.Native.Hash.HAS_PED_GOT_WEAPON, owner.H, a.Hash, false); }
        public bool Contains(WeaponDescriptor d) { return d != null && Nat.Call<bool>(GTA.Native.Hash.HAS_PED_GOT_WEAPON, owner.H, (uint)d.Hash, false); }
        public WeaponDescriptor Add(WeaponHash h) { Changed(); Nat.Run(GTA.Native.Hash.GIVE_WEAPON_TO_PED, owner.H, (uint)h, 0, false, false); return new WeaponDescriptor(owner, (uint)h); }
        public void Remove(WeaponHash h) { Changed(); Nat.Run(GTA.Native.Hash.REMOVE_WEAPON_FROM_PED, owner.H, (uint)h); }
        public void Clear() { Changed(); if (!owner.IsPlayer) Nat.Run(GTA.Native.Hash.REMOVE_ALL_PED_WEAPONS, owner.H, true); }
        public IEnumerator<WeaponDescriptor> GetEnumerator() { return Current().GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
    }

    public sealed class PedInventory
    {
        readonly Ped owner;
        internal PedInventory(Ped owner) { this.owner = owner; }
        public WeaponDescriptorCollection Weapons { get { return new WeaponDescriptorCollection(owner); } }
        public WeaponDescriptor GiveNewWeapon(WeaponAsset weapon, short ammo, bool equip) { return Give(weapon.Hash, ammo, equip); }
        public WeaponDescriptor GiveNewWeapon(WeaponDescriptor weapon, short ammo, bool equip) { return Give((uint)weapon.Hash, ammo, equip); }
        public WeaponDescriptor GiveNewWeapon(WeaponHash weapon, short ammo, bool equip) { return Give((uint)weapon, ammo, equip); }
        public WeaponDescriptor GiveNewWeapon(string weapon, short ammo, bool equip) { return Give(Nat.Joaat(weapon), ammo, equip); }
        WeaponDescriptor Give(uint hash, short ammo, bool equip)
        {
            Nat.Run(GTA.Native.Hash.GIVE_WEAPON_TO_PED, owner.H, hash, (int)ammo, false, equip);
            return new WeaponDescriptor(owner, hash);
        }
        public bool HasLoadedWeapon
        {
            get
            {
                uint cur = Nat.Call<uint>(GTA.Native.Hash.GET_SELECTED_PED_WEAPON, owner.H);
                return cur != (uint)WeaponHash.Unarmed && Nat.Call<int>(GTA.Native.Hash.GET_AMMO_IN_PED_WEAPON, owner.H, cur) > 0;
            }
        }
        public WeaponDescriptor EquippedWeapon
        {
            get { uint cur = Nat.Call<uint>(GTA.Native.Hash.GET_SELECTED_PED_WEAPON, owner.H); return cur == (uint)WeaponHash.Unarmed ? null : new WeaponDescriptor(owner, cur); }
            set { Nat.Run(GTA.Native.Hash.SET_CURRENT_PED_WEAPON, owner.H, value == null ? (uint)WeaponHash.Unarmed : (uint)value.Hash, true); }
        }
        public WeaponDescriptor EquippedWeaponObject { get { return EquippedWeapon; } }
        public void AddComponentToWeapon(WeaponAsset weapon, string component)
        {
            Nat.Run(GTA.Native.Hash.GIVE_WEAPON_COMPONENT_TO_PED, owner.H, weapon.Hash, Nat.Joaat(component));
        }
    }
}

namespace RageBridge
{
    // Blips created by plugins, so they can be removed if a plugin crashes or the bridge unloads.
    public static class BlipRegistry
    {
        static readonly HashSet<int> mine = new HashSet<int>();
        public static void Add(int h) { if (h != 0) mine.Add(h); }
        public static void Remove(int h) { mine.Remove(h); }
        public static IEnumerable<int> All { get { return mine.ToList(); } }
        public static void RemoveAll()
        {
            foreach (int h in mine.ToList())
                if (Nat.Call<bool>(Hash.DOES_BLIP_EXIST, h)) Nat.RunWithHandleRef(Hash.REMOVE_BLIP, h);
            mine.Clear();
        }

        // GTA blip palette indices: white 0, red 1, green 2, blue 3, yellow 5, light red 6, purple 7/27, orange 17,
        // pink 8, dark blue 38.
        static readonly int[] idx = { 0, 1, 2, 3, 5, 17, 27, 8, 38, 40 };
        static readonly int[,] rgb = { { 255, 255, 255 }, { 224, 50, 50 }, { 114, 204, 114 }, { 93, 182, 229 }, { 240, 200, 80 }, { 234, 142, 80 }, { 132, 102, 226 }, { 255, 135, 220 }, { 45, 110, 185 }, { 70, 70, 70 } };
        public static int NearestBlipColour(System.Drawing.Color c)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < idx.Length; i++)
            {
                double d = Math.Pow(c.R - rgb[i, 0], 2) + Math.Pow(c.G - rgb[i, 1], 2) + Math.Pow(c.B - rgb[i, 2], 2);
                if (d < bd) { bd = d; best = i; }
            }
            return idx[best];
        }
    }
}
