// Pure logic of the patrol engine (no game calls), covered by tests/RulesTests.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Xml.Linq;
using LSPD_First_Response;
using LSPD_First_Response.Engine.Scripting.Entities;
using LSPD_First_Response.Mod.Callouts;

namespace RageBridge
{
    public static class PersonaRules
    {
        static readonly string[] Male = { "James", "Michael", "Robert", "David", "William", "Carlos", "Luis", "Anthony", "Kevin", "Jason", "Marcus", "Tyrone", "Daniel", "Brian", "Eric", "Victor", "Hector", "Trevor", "Dwayne", "Steven", "Ronald", "Kenji", "Ivan", "Andre", "Jamal" };
        static readonly string[] Female = { "Mary", "Jennifer", "Linda", "Maria", "Jessica", "Ashley", "Tanisha", "Emily", "Sarah", "Michelle", "Rosa", "Kimberly", "Amanda", "Denise", "Grace", "Yuki", "Lucia", "Brittany", "Keisha", "Nicole", "Olivia", "Sofia", "Tracey", "Amber", "Megan" };
        static readonly string[] Surnames = { "Smith", "Johnson", "Williams", "Brown", "Jones", "Garcia", "Miller", "Davis", "Rodriguez", "Martinez", "Hernandez", "Lopez", "Wilson", "Anderson", "Thomas", "Taylor", "Moore", "Jackson", "Martin", "Lee", "Thompson", "White", "Harris", "Clark", "Lewis", "Robinson", "Walker", "Young", "Allen", "King", "Wright", "Scott", "Torres", "Nguyen", "Hill", "Flores", "Green", "Adams", "Nelson", "Baker", "Hall", "Rivera", "Campbell", "Mitchell", "Carter", "Roberts", "Kim", "Chen", "Patel", "Kowalski", "Petrov", "Okafor", "Delgado", "Vasquez" };

        public static int AgeOn(DateTime birthday, DateTime today)
        {
            int age = today.Year - birthday.Year;
            if (birthday.Date > today.AddYears(-age)) age--;
            return age;
        }

        public static PedModelAge EstimateAge(string model)
        {
            if (string.IsNullOrEmpty(model)) return PedModelAge.Unknown;
            string m = model.ToLowerInvariant();
            if (m.Contains("_y_")) return PedModelAge.Young;
            if (m.Contains("_o_")) return PedModelAge.Old;
            if (m.Contains("_m_")) return PedModelAge.Middle;
            return PedModelAge.Unknown;
        }

        public static DateTime RandomBirthday(PedModelAge age) { return BirthdayFor(age, new Random(Rng.Next(int.MaxValue)), DateTime.Today); }

        public static DateTime BirthdayFor(PedModelAge age, Random r, DateTime today)
        {
            int min = 18, max = 70;
            if (age == PedModelAge.Young) { min = 18; max = 30; }
            else if (age == PedModelAge.Middle) { min = 30; max = 55; }
            else if (age == PedModelAge.Old) { min = 55; max = 85; }
            int years = r.Next(min, max + 1);
            return today.AddYears(-years).AddDays(-r.Next(0, 364)).Date;
        }

        // Deterministic for a seed so a ped keeps the same identity if regenerated.
        public static Persona Generate(Gender gender, PedModelAge age, int seed)
        {
            var r = new Random(seed);
            if (gender == Gender.Random) gender = r.Next(2) == 0 ? Gender.Male : Gender.Female;
            string first = gender == Gender.Male ? Male[r.Next(Male.Length)] : Female[r.Next(Female.Length)];
            string last = Surnames[r.Next(Surnames.Length)];
            var p = new Persona(first, last, gender, BirthdayFor(age, r, DateTime.Today));
            int roll = r.Next(100);
            p.ELicenseState = roll < 78 ? ELicenseState.Valid : roll < 88 ? ELicenseState.Expired : roll < 95 ? ELicenseState.Suspended : ELicenseState.Unlicensed;
            p.Wanted = r.Next(100) < 5;
            p.TimesStopped = r.Next(100) < 70 ? r.Next(0, 3) : r.Next(3, 9);
            p.Citations = r.Next(0, p.TimesStopped + 1);
            string[] reasons = { "Active arrest warrant", "Wanted for theft", "Parole violation", "Wanted for assault" };
            if (p.Wanted) p.AdvisoryText = reasons[r.Next(reasons.Length)];
            p.RuntimeInfo.ModelAge = age;
            return p;
        }

        // Chance the ped resists / flees when stopped (0..1).
        public static float BaseResistance(Persona p, bool hasIllegalItems)
        {
            float c = 0.04f;
            if (p != null && p.Wanted) c += 0.35f;
            if (p != null && p.ELicenseState == ELicenseState.Suspended) c += 0.08f;
            if (hasIllegalItems) c += 0.12f;
            return Math.Min(0.9f, c);
        }
    }

    public static class PlateRules
    {
        const string L = "ABCDEFGHJKLMNPRSTUVWXYZ";
        // San Andreas style: 2 digits, 3 letters, 3 digits (8 chars, fits the game plate).
        public static string Random(Random r)
        {
            var sb = new StringBuilder();
            sb.Append(r.Next(10)).Append(r.Next(10));
            for (int i = 0; i < 3; i++) sb.Append(L[r.Next(L.Length)]);
            for (int i = 0; i < 3; i++) sb.Append(r.Next(10));
            return sb.ToString();
        }
    }

    public static class CalloutRules
    {
        public static int Weight(CalloutProbability p)
        {
            switch (p)
            {
                case CalloutProbability.Always: return 60;
                case CalloutProbability.VeryHigh: return 40;
                case CalloutProbability.High: return 25;
                case CalloutProbability.Medium: return 15;
                case CalloutProbability.Low: return 8;
                case CalloutProbability.VeryLow: return 3;
                default: return 0;
            }
        }

        // Weighted pick; recently played callouts get their weight divided to avoid repeats.
        public static T Pick<T>(IList<T> items, Func<T, int> weight, Func<T, bool> recent, Random r)
        {
            int total = 0;
            var w = new int[items.Count];
            for (int i = 0; i < items.Count; i++) { w[i] = Math.Max(0, weight(items[i])); if (recent(items[i])) w[i] /= 4; total += w[i]; }
            if (total <= 0) return default(T);
            int roll = r.Next(total);
            for (int i = 0; i < items.Count; i++) { if (roll < w[i]) return items[i]; roll -= w[i]; }
            return items[items.Count - 1];
        }

        public static int NextDelaySeconds(int min, int max, Random r) { return min >= max ? min : r.Next(min, max + 1); }
    }

    public static class ScannerRules
    {
        // "ATTENTION_ALL_UNITS_01.wav" -> "ATTENTION_ALL_UNITS"; "REMAIN_IN_THE_AREA_2.wav" -> "REMAIN_IN_THE_AREA";
        // "ALLSTARS6.wav" -> "ALLSTARS6" (no underscore before the number: part of the name).
        public static string KeyFromFile(string fileName)
        {
            string n = System.IO.Path.GetFileNameWithoutExtension(fileName ?? "").ToUpperInvariant();
            int u = n.LastIndexOf('_');
            if (u > 0 && u < n.Length - 1 && n.Substring(u + 1).All(char.IsDigit)) n = n.Substring(0, u);
            return n;
        }

        public static List<string> Tokenize(string sound)
        {
            return (sound ?? "").Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim().ToUpperInvariant()).ToList();
        }

        // Zone label ("Mission Row", "Los Santos International Airport") -> "AREA_MISSION_ROW".
        public static string AreaKey(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            var sb = new StringBuilder("AREA_");
            bool us = false;
            foreach (char ch in label.ToUpperInvariant())
            {
                if (char.IsLetterOrDigit(ch)) { sb.Append(ch); us = false; }
                else if (!us && ch != '\'' && ch != '.') { sb.Append('_'); us = true; }
            }
            return sb.ToString().TrimEnd('_');
        }

        // Best AREA_ key for a zone label among available keys: exact, else longest shared word prefix.
        public static string BestArea(string label, ICollection<string> keys)
        {
            string want = AreaKey(label);
            if (want == null) return null;
            if (keys.Contains(want)) return want;
            string best = null; int bestScore = 0;
            string[] words = want.Substring(5).Split('_');
            foreach (string k in keys)
            {
                if (!k.StartsWith("AREA_")) continue;
                string[] kw = k.Substring(5).Split('_');
                int score = words.Count(w => w.Length > 2 && kw.Contains(w));
                if (score > bestScore) { bestScore = score; best = k; }
            }
            return best;
        }
    }

    public sealed class Citation { public string Group, Name; public int Fine; }
    public sealed class Charge { public string Name; public bool Traffic; }
    public sealed class QA { public string Question; public List<string> Answers = new List<string>(); }
    public sealed class Station { public string Name, Agency; public Rage.Vector3 Position, DropOff; public float Heading; }

    public static class DataRules
    {
        public static List<Citation> ParseCitations(string xml)
        {
            var list = new List<Citation>();
            foreach (XElement g in XDocument.Parse(xml).Root.Elements("CitationGroup"))
                foreach (XElement c in g.Elements("Citation"))
                {
                    int fine; int.TryParse((string)c.Attribute("fine"), out fine);
                    list.Add(new Citation { Group = (string)g.Attribute("name") ?? "", Name = (string)c.Attribute("name") ?? "", Fine = fine });
                }
            return list;
        }

        public static List<Charge> ParseCharges(string xml)
        {
            var list = new List<Charge>();
            foreach (XElement c in XDocument.Parse(xml).Descendants("Charge"))
                list.Add(new Charge { Name = (string)c.Attribute("name") ?? "", Traffic = string.Equals((string)c.Attribute("traffic"), "true", StringComparison.OrdinalIgnoreCase) });
            return list;
        }

        // StopThePed TrafficStopQuestions.xml / CustomQuestions.xml: <X><Question/><Answers><Answer/>...</Answers></X>
        public static List<QA> ParseQuestions(string xml)
        {
            var list = new List<QA>();
            foreach (XElement q in XDocument.Parse(xml).Root.Elements())
            {
                string question = (string)q.Element("Question");
                if (string.IsNullOrEmpty(question)) continue;
                var qa = new QA { Question = StripCodes(question) };
                XElement ans = q.Element("Answers");
                if (ans != null) qa.Answers.AddRange(ans.Elements("Answer").Select(a => StripCodes(a.Value)).Where(a => a.Length > 0));
                if (qa.Answers.Count > 0) list.Add(qa);
            }
            return list;
        }

        // StopThePed PedAnswers.xml: <Category question="..."><Positive><Answer/>..</Positive><Negative>..</Negative></Category>
        public static List<QA> ParsePedAnswers(string xml, bool negative)
        {
            var list = new List<QA>();
            foreach (XElement c in XDocument.Parse(xml).Root.Elements())
            {
                string question = (string)c.Attribute("question");
                if (string.IsNullOrEmpty(question)) continue;
                XElement set = c.Element(negative ? "Negative" : "Positive") ?? c.Element("Positive");
                if (set == null) continue;
                var qa = new QA { Question = StripCodes(question) };
                qa.Answers.AddRange(set.Elements("Answer").Select(a => StripCodes(a.Value)).Where(a => a.Length > 0));
                if (qa.Answers.Count > 0) list.Add(qa);
            }
            return list;
        }

        public static string StripCodes(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            bool inCode = false;
            foreach (char ch in s)
            {
                if (ch == '~') { inCode = !inCode; continue; }
                if (!inCode) sb.Append(ch);
            }
            return sb.ToString().Replace('’', '\'').Trim();
        }

        public static Dictionary<string, string> ParseRegions(string xml)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (XElement r in XDocument.Parse(xml).Root.Elements("Region"))
            {
                string name = (string)r.Element("Name");
                XElement zones = r.Element("Zones");
                if (name == null || zones == null) continue;
                foreach (XElement z in zones.Elements("Zone")) map[z.Value.Trim()] = name;
            }
            return map;
        }

        public static List<Station> ParseStations(string xml)
        {
            var list = new List<Station>();
            foreach (XElement s in XDocument.Parse(xml).Root.Elements("Station"))
            {
                Rage.Vector3 pos;
                if (!TryVec((string)s.Element("Position"), out pos)) continue;
                Rage.Vector3 drop;
                if (!TryVec((string)s.Element("DropOffPosition"), out drop)) drop = pos;
                float h; TryFloat((string)s.Element("Heading"), out h);
                list.Add(new Station { Name = (string)s.Element("Name") ?? "Station", Agency = (string)s.Element("Agency") ?? "lspd", Position = pos, DropOff = drop, Heading = h });
            }
            return list;
        }

        // "826.8f, -1290f, 28.24f" or "528.27f, -26.18f, 70.62f; 210f" (heading after ';' ignored).
        public static bool TryVec(string s, out Rage.Vector3 v)
        {
            v = Rage.Vector3.Zero;
            if (string.IsNullOrEmpty(s)) return false;
            string[] p = s.Split(';')[0].Split(',');
            float x, y, z;
            if (p.Length < 3 || !TryFloat(p[0], out x) || !TryFloat(p[1], out y) || !TryFloat(p[2], out z)) return false;
            v = new Rage.Vector3(x, y, z);
            return true;
        }
        public static bool TryFloat(string s, out float f)
        {
            f = 0;
            return s != null && float.TryParse(s.Trim().TrimEnd('f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out f);
        }
    }

    // IL token walker for the compatibility analyzer: lists metadata tokens a method body references.
    public static class IlScan
    {
        static readonly Dictionary<short, OperandType> ops = new Dictionary<short, OperandType>();
        static IlScan()
        {
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                var o = (OpCode)f.GetValue(null);
                ops[o.Value] = o.OperandType;
            }
        }

        public static List<int> Tokens(byte[] il)
        {
            var res = new List<int>();
            if (il == null) return res;
            int i = 0;
            while (i < il.Length)
            {
                short code = il[i];
                i++;
                if (code == 0xFE && i < il.Length) { code = (short)(0xFE00 | il[i]); i++; }
                OperandType t;
                if (!ops.TryGetValue(code, out t)) break; // unknown opcode: stop rather than misread
                switch (t)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: i += 1; break;
                    case OperandType.InlineVar: i += 2; break;
                    case OperandType.InlineBrTarget: case OperandType.InlineI: case OperandType.ShortInlineR: case OperandType.InlineSig: i += 4; break;
                    case OperandType.InlineI8: case OperandType.InlineR: i += 8; break;
                    case OperandType.InlineSwitch:
                        if (i + 4 > il.Length) return res;
                        int n = BitConverter.ToInt32(il, i); i += 4 + 4 * n; break;
                    case OperandType.InlineString: i += 4; break;
                    case OperandType.InlineField: case OperandType.InlineMethod: case OperandType.InlineType: case OperandType.InlineTok:
                        if (i + 4 > il.Length) return res;
                        res.Add(BitConverter.ToInt32(il, i)); i += 4; break;
                    default: i += 4; break;
                }
            }
            return res;
        }

        public static int Table(int token) { return (int)((uint)token >> 24); }
    }
}
