// Rage Bridge V - RPH InitializationFile: plugin INI read/write (paths relative to the game folder).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Rage
{
    public sealed class InitializationFile
    {
        readonly string path;
        public InitializationFile(string path) { this.path = RageBridge.Paths.Resolve(path); }
        public InitializationFile(string path, bool keepOpen) : this(path) { }
        public string FileName { get { return path; } }

        public bool Exists() { return File.Exists(path); }
        public void Create()
        {
            if (Exists()) return;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, "");
        }

        public bool DoesSectionExist(string section) { return RageBridge.Ini.Parse(Lines()).ContainsKey(section); }
        public bool DoesKeyExist(string section, string key) { return RageBridge.Ini.Get(Lines(), section, key) != null; }
        public string[] GetSectionNames() { return new List<string>(RageBridge.Ini.Parse(Lines()).Keys).ToArray(); }
        public string[] GetKeyNames(string section)
        {
            Dictionary<string, string> s;
            return RageBridge.Ini.Parse(Lines()).TryGetValue(section, out s) ? new List<string>(s.Keys).ToArray() : new string[0];
        }

        public string ReadString(string section, string key) { return ReadString(section, key, ""); }
        public string ReadString(string section, string key, string defaultValue) { return RageBridge.Ini.Get(Lines(), section, key) ?? defaultValue; }
        public bool ReadBoolean(string section, string key) { return ReadBoolean(section, key, false); }
        public bool ReadBoolean(string section, string key, bool defaultValue) { bool b; return RageBridge.Ini.TryBool(ReadString(section, key, null), out b) ? b : defaultValue; }
        public short ReadInt16(string section, string key, short defaultValue) { short v; return short.TryParse(ReadString(section, key, null), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : defaultValue; }
        public int ReadInt32(string section, string key) { return ReadInt32(section, key, 0); }
        public int ReadInt32(string section, string key, int defaultValue) { int v; return int.TryParse(ReadString(section, key, null), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : defaultValue; }
        public uint ReadUInt32(string section, string key, uint defaultValue) { uint v; return uint.TryParse(ReadString(section, key, null), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : defaultValue; }
        public float ReadSingle(string section, string key) { return ReadSingle(section, key, 0f); }
        public float ReadSingle(string section, string key, float defaultValue) { float v; return RageBridge.Ini.TryFloat(ReadString(section, key, null), out v) ? v : defaultValue; }
        public double ReadDouble(string section, string key, double defaultValue)
        {
            string s = ReadString(section, key, null);
            if (s == null) return defaultValue;
            s = s.Trim().TrimEnd('f', 'F', 'd', 'D');
            if (s.IndexOf(',') >= 0 && s.IndexOf('.') < 0) s = s.Replace(',', '.');
            double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : defaultValue;
        }
        public T ReadEnum<T>(string section, string key, T defaultValue)
        {
            object v = RageBridge.Ini.ParseAs(typeof(T), ReadString(section, key, null));
            return v == null ? defaultValue : (T)v;
        }
        public object Read(Type type, string section, string key, object defaultValue)
        {
            object v = RageBridge.Ini.ParseAs(type, ReadString(section, key, null));
            return v ?? defaultValue;
        }
        public T Read<T>(string section, string key, T defaultValue) { return (T)Read(typeof(T), section, key, defaultValue); }

        public void Write(string section, string key, string value) { Save(RageBridge.Ini.Set(Lines(), section, key, value)); }
        public void Write(string section, string key, bool value) { Write(section, key, value ? "true" : "false"); }
        public void Write(string section, string key, int value) { Write(section, key, value.ToString(CultureInfo.InvariantCulture)); }
        public void Write(string section, string key, float value) { Write(section, key, value.ToString(CultureInfo.InvariantCulture)); }
        public void Write(string section, string key, Enum value) { Write(section, key, value.ToString()); }
        public void Write(string section, string key, object value)
        {
            string s = value == null ? "" : value is IFormattable ? ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture) : value.ToString();
            Write(section, key, s);
        }
        public void DeleteKey(string section, string key) { Save(RageBridge.Ini.Remove(Lines(), section, key)); }

        // Keep the file's own encoding: plugin INIs are often ANSI; decoding them as UTF-8 and writing back would
        // turn accented characters into U+FFFD in sections the plugin never touched.
        Encoding encoding;
        List<string> Lines()
        {
            if (!File.Exists(path)) return new List<string>();
            byte[] b = File.ReadAllBytes(path);
            encoding = RageBridge.Ini.Detect(b);
            string text = encoding.GetString(b);
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            return new List<string>(text.Replace("\r\n", "\n").Split('\n'));
        }
        void Save(List<string> lines)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            while (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
            File.WriteAllText(path, string.Join("\r\n", lines.ToArray()) + "\r\n", encoding ?? new UTF8Encoding(false));
        }
    }
}

namespace RageBridge
{
    // Pure INI logic (unit-tested): case-insensitive sections/keys, ';' '#' '//' comments, order-preserving writes.
    public static class Ini
    {
        static bool IsComment(string t) { return t.StartsWith(";") || t.StartsWith("#") || t.StartsWith("//"); }
        static string SectionOf(string t) { return t.StartsWith("[") && t.EndsWith("]") ? t.Substring(1, t.Length - 2).Trim() : null; }

        public static Dictionary<string, Dictionary<string, string>> Parse(IList<string> lines)
        {
            var res = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> cur = null;
            foreach (string raw in lines)
            {
                string t = raw.Trim();
                if (t.Length == 0 || IsComment(t)) continue;
                string s = SectionOf(t);
                if (s != null)
                {
                    if (!res.TryGetValue(s, out cur)) res[s] = cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }
                int eq = t.IndexOf('=');
                if (eq <= 0 || cur == null) continue;
                string k = t.Substring(0, eq).Trim();
                if (!cur.ContainsKey(k)) cur[k] = t.Substring(eq + 1).Trim();
            }
            return res;
        }

        public static string Get(IList<string> lines, string section, string key)
        {
            Dictionary<string, string> s; string v;
            return Parse(lines).TryGetValue(section ?? "", out s) && s.TryGetValue(key ?? "", out v) ? v : null;
        }

        public static List<string> Set(List<string> lines, string section, string key, string value)
        {
            int secStart = -1, secEnd = lines.Count;
            for (int i = 0; i < lines.Count; i++)
            {
                string s = SectionOf(lines[i].Trim());
                if (s == null) continue;
                if (secStart >= 0) { secEnd = i; break; }
                if (string.Equals(s, section, StringComparison.OrdinalIgnoreCase)) secStart = i;
            }
            if (secStart < 0)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add("");
                lines.Add("[" + section + "]");
                lines.Add(key + "=" + value);
                return lines;
            }
            int lastKey = secStart;
            for (int i = secStart + 1; i < secEnd; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0 || IsComment(t)) continue;
                lastKey = i;
                int eq = t.IndexOf('=');
                if (eq > 0 && string.Equals(t.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = t.Substring(0, eq).Trim() + "=" + value;
                    return lines;
                }
            }
            lines.Insert(lastKey + 1, key + "=" + value);
            return lines;
        }

        public static List<string> Remove(List<string> lines, string section, string key)
        {
            bool inSec = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                string s = SectionOf(t);
                if (s != null) { inSec = string.Equals(s, section, StringComparison.OrdinalIgnoreCase); continue; }
                int eq = t.IndexOf('=');
                if (inSec && eq > 0 && string.Equals(t.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase)) { lines.RemoveAt(i); break; }
            }
            return lines;
        }

        // UTF-8 (with or without BOM) when the bytes are valid UTF-8, else the system ANSI code page.
        public static Encoding Detect(byte[] b)
        {
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return new UTF8Encoding(true);
            try { new UTF8Encoding(false, true).GetString(b); return new UTF8Encoding(false); }
            catch (DecoderFallbackException) { return Encoding.Default; }
        }

        public static bool TryBool(string v, out bool b)
        {
            b = false;
            if (v == null) return false;
            switch (v.Trim().ToLowerInvariant())
            {
                case "true": case "1": case "yes": case "on": case "oui": b = true; return true;
                case "false": case "0": case "no": case "off": case "non": b = false; return true;
            }
            return false;
        }

        // Accepts "1.5" and, for French-locale hand edits, "1,5".
        public static bool TryFloat(string v, out float f)
        {
            f = 0;
            if (v == null) return false;
            string s = v.Trim().TrimEnd('f', 'F');
            if (s.IndexOf(',') >= 0 && s.IndexOf('.') < 0) s = s.Replace(',', '.');
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f);
        }

        public static object ParseAs(Type t, string v)
        {
            if (v == null) return null;
            try
            {
                if (t == typeof(string)) return v;
                if (t.IsEnum)
                {
                    // "Control, K" / "Control+K" / "K" / "70"
                    string s = v.Replace('+', ',').Replace('|', ',');
                    return Enum.Parse(t, s, true);
                }
                if (t == typeof(bool)) { bool b; return TryBool(v, out b) ? (object)b : null; }
                if (t == typeof(float)) { float f; return TryFloat(v, out f) ? (object)f : null; }
                if (t == typeof(double)) { float f; return TryFloat(v, out f) ? (object)(double)f : null; }
                return Convert.ChangeType(v.Trim(), t, CultureInfo.InvariantCulture);
            }
            catch { return null; }
        }
    }
}
