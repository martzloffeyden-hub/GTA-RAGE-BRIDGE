// Rage Bridge V - clean-room implementation of the RAGE Plugin Hook math types used by installed LSPDFR plugins.
// Layouts match RPH (Vector3 = 3 public float fields X,Y,Z) because plugins read the fields directly.
using System;
using System.Collections.Generic;

namespace Rage
{
    public interface ISpatial
    {
        Vector3 Position { get; }
    }

    public struct Vector2
    {
        public float X, Y;
        public Vector2(float x, float y) { X = x; Y = y; }
        public static bool operator ==(Vector2 a, Vector2 b) { return a.X == b.X && a.Y == b.Y; }
        public static bool operator !=(Vector2 a, Vector2 b) { return !(a == b); }
        public override bool Equals(object o) { return o is Vector2 && (Vector2)o == this; }
        public override int GetHashCode() { return X.GetHashCode() ^ (Y.GetHashCode() << 1); }
        public override string ToString() { return "X:" + X + " Y:" + Y; }
    }

    public struct Vector3
    {
        public float X, Y, Z;
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static Vector3 Zero { get { return new Vector3(0, 0, 0); } }
        public static Vector3 WorldUp { get { return new Vector3(0, 0, 1); } }
        public static Vector3 RelativeFront { get { return new Vector3(0, 1, 0); } }
        public static Vector3 RelativeBack { get { return new Vector3(0, -1, 0); } }
        public static Vector3 RelativeLeft { get { return new Vector3(-1, 0, 0); } }
        public static Vector3 RelativeRight { get { return new Vector3(1, 0, 0); } }

        public float Length() { return (float)Math.Sqrt(X * X + Y * Y + Z * Z); }
        public float LengthSquared() { return X * X + Y * Y + Z * Z; }

        // RPH spreads spawn points around a position on the ground plane; keeping Z avoids under-map spawns.
        public Vector3 Around(float distance) { return Around2D(distance); }
        public Vector3 Around(float min, float max) { return Around2D(min, max); }
        public Vector3 Around2D(float distance)
        {
            double a = RageBridge.Rng.NextDouble() * Math.PI * 2;
            return new Vector3(X + (float)(Math.Cos(a) * distance), Y + (float)(Math.Sin(a) * distance), Z);
        }
        public Vector3 Around2D(float min, float max) { return Around2D(min + (float)RageBridge.Rng.NextDouble() * (max - min)); }

        public float DistanceTo(ISpatial s) { return s == null ? float.MaxValue : Distance(this, s.Position); }
        public float DistanceTo(Vector3 v) { return Distance(this, v); }
        public float DistanceTo2D(Vector3 v) { float dx = X - v.X, dy = Y - v.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        public float DistanceTo2D(ISpatial s) { return s == null ? float.MaxValue : DistanceTo2D(s.Position); }

        public static float Distance(Vector3 a, Vector3 b) { return (a - b).Length(); }
        public static float DistanceSquared(Vector3 a, Vector3 b) { return (a - b).LengthSquared(); }
        public static Vector3 Normalize(Vector3 v) { float l = v.Length(); return l < 1e-6f ? Zero : new Vector3(v.X / l, v.Y / l, v.Z / l); }
        public void Normalize() { this = Normalize(this); }
        public Vector3 ToNormalized() { return Normalize(this); }
        public static Vector3 Cross(Vector3 a, Vector3 b) { return new Vector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        public static float Dot(Vector3 a, Vector3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public float ToHeading() { return MathHelper.ConvertDirectionToHeading(this); }

        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static Vector3 operator -(Vector3 a) { return new Vector3(-a.X, -a.Y, -a.Z); }
        public static Vector3 operator *(Vector3 a, float f) { return new Vector3(a.X * f, a.Y * f, a.Z * f); }
        public static Vector3 operator *(float f, Vector3 a) { return a * f; }
        public static Vector3 operator /(Vector3 a, float f) { return new Vector3(a.X / f, a.Y / f, a.Z / f); }
        public static bool operator ==(Vector3 a, Vector3 b) { return a.X == b.X && a.Y == b.Y && a.Z == b.Z; }
        public static bool operator !=(Vector3 a, Vector3 b) { return !(a == b); }
        public override bool Equals(object o) { return o is Vector3 && (Vector3)o == this; }
        public override int GetHashCode() { return X.GetHashCode() ^ (Y.GetHashCode() << 2) ^ (Z.GetHashCode() >> 2); }
        public override string ToString() { return "X:" + X.ToString("0.00") + " Y:" + Y.ToString("0.00") + " Z:" + Z.ToString("0.00"); }
    }

    public struct Rotator
    {
        public float Pitch, Roll, Yaw;
        public Rotator(float pitch, float roll, float yaw) { Pitch = pitch; Roll = roll; Yaw = yaw; }
        public static Rotator Zero { get { return new Rotator(0, 0, 0); } }
        public Vector3 ToVector()
        {
            double p = MathHelper.ConvertDegreesToRadians(Pitch), y = MathHelper.ConvertDegreesToRadians(Yaw);
            return new Vector3((float)(-Math.Sin(y) * Math.Cos(p)), (float)(Math.Cos(y) * Math.Cos(p)), (float)Math.Sin(p));
        }
        public override string ToString() { return "P:" + Pitch + " R:" + Roll + " Y:" + Yaw; }
    }

    public struct Quaternion
    {
        public float X, Y, Z, W;
        public Quaternion(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
    }

    public static class MathHelper
    {
        public static float ConvertDegreesToRadians(float degrees) { return degrees * (float)Math.PI / 180f; }
        public static float ConvertRadiansToDegrees(float radians) { return radians * 180f / (float)Math.PI; }
        public static float ConvertMetersPerSecondToMilesPerHour(float ms) { return ms * 2.236936f; }
        public static float ConvertMilesPerHourToMetersPerSecond(float mph) { return mph / 2.236936f; }
        public static float ConvertMetersPerSecondToKilometersPerHour(float ms) { return ms * 3.6f; }
        public static float ConvertKilometersPerHourToMetersPerSecond(float kmh) { return kmh / 3.6f; }

        // GTA headings: 0 = north (+Y), counter-clockwise in degrees.
        public static Vector3 ConvertHeadingToDirection(float heading)
        {
            double r = ConvertDegreesToRadians(heading);
            return new Vector3((float)-Math.Sin(r), (float)Math.Cos(r), 0);
        }
        public static float ConvertDirectionToHeading(Vector3 d)
        {
            float h = ConvertRadiansToDegrees((float)Math.Atan2(-d.X, d.Y));
            return h < 0 ? h + 360f : h;
        }
        public static float NormalizeHeading(float h) { h %= 360f; return h < 0 ? h + 360f : h; }

        public static float GetRandomSingle(float min, float max) { return min + (float)RageBridge.Rng.NextDouble() * (max - min); }
        public static double GetRandomDouble(double min, double max) { return min + RageBridge.Rng.NextDouble() * (max - min); }
        public static int GetRandomInteger(int max) { return RageBridge.Rng.Next(max); }
        public static int GetRandomInteger(int min, int max) { return RageBridge.Rng.Next(min, max); }

        public static T Clamp<T>(T value, T min, T max)
        {
            var c = Comparer<T>.Default;
            if (c.Compare(value, min) < 0) return min;
            if (c.Compare(value, max) > 0) return max;
            return value;
        }
    }
}
