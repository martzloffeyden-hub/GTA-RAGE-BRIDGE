// Unit tests for Rage Bridge V pure logic (no game needed). Exit code = failures.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using LSPD_First_Response;
using LSPD_First_Response.Engine.Scripting.Entities;
using LSPD_First_Response.Mod.Callouts;
using RageBridge;

static class RulesTests
{
    static int fails, passes;
    static void Check(bool ok, string what) { if (ok) passes++; else { fails++; Console.WriteLine("FAIL " + what); } }

    static int Main()
    {
        string game = Environment.GetEnvironmentVariable("GTAV_DIR") ?? ""; // optional: enables the checks on real LSPDFR data files
        Paths.SetGame(game);

        // joaat = GET_HASH_KEY
        Check(Nat.Joaat("adder") == 0xB779A091u, "joaat adder");
        Check(Nat.Joaat("ADDER") == Nat.Joaat("adder"), "joaat case-insensitive");

        // native names
        Check(NativeBridge.ParseName("SET_PED_COMBAT_ABILITY") != 0, "native by name");
        Check(NativeBridge.ParseName("x5A5F40FE637EB584") == 0x5A5F40FE637EB584UL, "native x-hash");
        Check(NativeBridge.ParseName("_0x5A5F40FE637EB584") == 0x5A5F40FE637EB584UL, "native _0x-hash");
        Check(NativeBridge.ParseName("0xABCDEF12") == 0xABCDEF12UL, "native 0x-hash");
        Check(NativeBridge.ParseName("NOT_A_REAL_NATIVE_XYZ") == 0, "unknown native");

        // INI
        var lines = new List<string> { "; comment", "[Main]", "Key = E", "Speed=1.5", "", "[Other]", "A=1" };
        Check(Ini.Get(lines, "main", "key") == "E", "ini case-insensitive get");
        Check(Ini.Get(lines, "Main", "Missing") == null, "ini missing");
        Ini.Set(lines, "Main", "Speed", "2.5");
        Check(Ini.Get(lines, "Main", "Speed") == "2.5" && lines.Count == 7, "ini replace in place");
        Ini.Set(lines, "Main", "New", "x");
        Check(lines.IndexOf("New=x") == 4, "ini insert after last key of section");
        Ini.Set(lines, "Fresh", "K", "v");
        Check(Ini.Get(lines, "Fresh", "K") == "v", "ini new section");
        Ini.Remove(lines, "Other", "A");
        Check(Ini.Get(lines, "Other", "A") == null, "ini remove");
        float f; Check(Ini.TryFloat("1,5", out f) && Math.Abs(f - 1.5f) < 1e-6, "ini comma float");
        Check(Ini.TryFloat("2.25f", out f) && Math.Abs(f - 2.25f) < 1e-6, "ini f-suffix float");
        bool b; Check(Ini.TryBool("Oui", out b) && b, "ini bool oui");
        Check((Keys)Ini.ParseAs(typeof(Keys), "Control+K") == (Keys.Control | Keys.K), "ini keys combo");
        Check((Keys)Ini.ParseAs(typeof(Keys), "end") == Keys.End, "ini keys case");
        Check(Ini.ParseAs(typeof(int), "abc") == null, "ini bad int");
        Check(Ini.Detect(new byte[] { 0x63, 0xE9, 0x0D, 0x0A }).CodePage == System.Text.Encoding.Default.CodePage, "ini ANSI bytes keep ANSI");
        Check(Ini.Detect(new byte[] { 0x63, 0xC3, 0xA9 }).WebName == "utf-8", "ini UTF-8 bytes stay UTF-8");
        Check(Ini.Detect(new byte[] { 0xEF, 0xBB, 0xBF, 0x41 }).GetPreamble().Length == 3, "ini UTF-8 BOM kept");

        // personas
        Persona p1 = PersonaRules.Generate(Gender.Female, PedModelAge.Old, 1234), p2 = PersonaRules.Generate(Gender.Female, PedModelAge.Old, 1234);
        Check(p1.FullName == p2.FullName && p1.Birthday == p2.Birthday && p1.Wanted == p2.Wanted, "persona deterministic");
        Check(p1.Gender == Gender.Female && p1.Age >= 54 && p1.Age <= 86, "persona old female age " + p1.Age);
        Check(PersonaRules.AgeOn(new DateTime(2000, 12, 31), new DateTime(2026, 11, 16)) == 25, "age before birthday");
        Check(PersonaRules.AgeOn(new DateTime(2000, 1, 1), new DateTime(2026, 11, 16)) == 26, "age after birthday");
        Check(PersonaRules.EstimateAge("a_m_y_hipster_01") == PedModelAge.Young && PersonaRules.EstimateAge("a_f_o_soucent_01") == PedModelAge.Old, "age from model");
        int wanted = 0; for (int i = 0; i < 2000; i++) if (PersonaRules.Generate(Gender.Random, PedModelAge.Unknown, i).Wanted) wanted++;
        Check(wanted > 40 && wanted < 180, "wanted rate ~5% (" + wanted + ")");
        Check(PersonaRules.BaseResistance(new Persona("A", "B", Gender.Male) { Wanted = true }, true) > PersonaRules.BaseResistance(new Persona("A", "B", Gender.Male), false), "resistance wanted > clean");

        // plates
        string plate = PlateRules.Random(new Random(7));
        Check(plate.Length == 8 && char.IsDigit(plate[0]) && char.IsLetter(plate[2]) && char.IsDigit(plate[7]), "plate format " + plate);

        // callouts
        Check(CalloutRules.Weight(CalloutProbability.Never) == 0 && CalloutRules.Weight(CalloutProbability.VeryHigh) > CalloutRules.Weight(CalloutProbability.Low), "callout weights");
        var items = new List<string> { "a", "b", "c" };
        var counts = new Dictionary<string, int> { { "a", 0 }, { "b", 0 }, { "c", 0 } };
        var rnd = new Random(1);
        for (int i = 0; i < 3000; i++) counts[CalloutRules.Pick(items, s => s == "a" ? 60 : s == "b" ? 30 : 0, s => false, rnd)]++;
        Check(counts["c"] == 0 && counts["a"] > counts["b"] * 1.5, "weighted pick");
        int recentA = 0; for (int i = 0; i < 3000; i++) if (CalloutRules.Pick(items, s => 30, s => s == "a", rnd) == "a") recentA++;
        Check(recentA < 600, "recent callouts damped (" + recentA + ")");
        Check(CalloutRules.Pick(new List<string>(), s => 1, s => false, rnd) == null, "pick empty");

        // scanner
        Check(ScannerRules.KeyFromFile(@"x\ATTENTION_ALL_UNITS_01.wav") == "ATTENTION_ALL_UNITS", "scanner key _01");
        Check(ScannerRules.KeyFromFile("REMAIN_IN_THE_AREA_2.wav") == "REMAIN_IN_THE_AREA", "scanner key _2");
        Check(ScannerRules.KeyFromFile("ALLSTARS6.wav") == "ALLSTARS6", "scanner key no underscore");
        Check(ScannerRules.AreaKey("Los Santos International Airport") == "AREA_LOS_SANTOS_INTERNATIONAL_AIRPORT", "area key");
        Check(ScannerRules.AreaKey("Rockford Hills") == "AREA_ROCKFORD_HILLS", "area key 2");
        var keys = new List<string> { "AREA_ALTA", "AREA_DOWNTOWN_VINEWOOD", "AREA_LOS_SANTOS_INTERNATIONAL", "WE_HAVE" };
        Check(ScannerRules.BestArea("Alta", keys) == "AREA_ALTA", "best area exact");
        Check(ScannerRules.BestArea("Los Santos International Airport", keys) == "AREA_LOS_SANTOS_INTERNATIONAL", "best area partial");
        Check(ScannerRules.Tokenize(" we_have  CRIME_X,in_or_on_position ").SequenceEqual(new[] { "WE_HAVE", "CRIME_X", "IN_OR_ON_POSITION" }), "tokenize");

        // audio
        var pcm = new short[] { 0, 1000, -1000, 32000, -32000, 5 };
        int rate; short[] back = AudioDsp.ReadWav(AudioDsp.WriteWav(pcm, 22050), out rate);
        Check(rate == 22050 && back != null && back.SequenceEqual(pcm), "wav roundtrip");
        Check(AudioDsp.Resample(new short[44100], 44100, 32000).Length == 32000, "resample length");
        short[] loud = AudioDsp.Gain(new short[] { 30000, -30000 }, 2f);
        Check(loud[0] == 32767 && loud[1] == -32767, "gain clamps");
        short[] radio = AudioDsp.Radio(Enumerable.Range(0, 3200).Select(i => (short)(Math.Sin(i * 0.3) * 20000)).ToArray(), 32000);
        Check(radio.All(s => s > -32768), "radio bounded");
        string wav = Path.Combine(game, @"lspdfr\audio\scanner\ATTENTION_ALL_UNITS\ATTENTION_ALL_UNITS_01.wav");
        if (File.Exists(wav)) { int r2; Check(AudioDsp.ReadWav(File.ReadAllBytes(wav), out r2) != null && r2 > 8000, "real LSPDFR wav parses"); }

        // LSPDFR data
        var st = DataRules.ParseStations("<PoliceStations><Station><Name>A</Name><Agency>lspd</Agency><Position>826.8f, -1290f, 28.24f</Position><Heading>270f</Heading><GaragePosition>1f, 2f, 3f; 90f</GaragePosition></Station><Station><Name>Bad</Name></Station></PoliceStations>");
        Check(st.Count == 1 && Math.Abs(st[0].Position.Y + 1290f) < 0.01 && Math.Abs(st[0].Heading - 270f) < 0.01 && st[0].DropOff == st[0].Position, "stations parse");
        Rage.Vector3 v; Check(DataRules.TryVec("528.27f, -26.18f, 70.62f; 210f", out v) && Math.Abs(v.Z - 70.62f) < 0.01, "vec with heading");
        var cit = DataRules.ParseCitations("<CompuLiteCitations><CitationGroup name=\"Traffic\"><Citation name=\"Speeding\" fine=\"250\"/></CitationGroup></CompuLiteCitations>");
        Check(cit.Count == 1 && cit[0].Fine == 250 && cit[0].Group == "Traffic", "citations parse");
        var qa = DataRules.ParseQuestions("<Q><X><Question>~w~Hello ___~s~</Question><Answers><Answer>Hi.</Answer><Answer>Yo\u2019</Answer></Answers></X><Y><Question>empty</Question></Y></Q>");
        Check(qa.Count == 1 && qa[0].Question == "Hello ___" && qa[0].Answers[1] == "Yo'", "questions parse");
        var pa = DataRules.ParsePedAnswers("<P><Drinking question=\"Q1\"><Positive><Answer>Yes</Answer></Positive><Negative><Answer>No</Answer></Negative></Drinking></P>", true);
        Check(pa.Count == 1 && pa[0].Answers[0] == "No", "ped answers negative");
        var reg = DataRules.ParseRegions("<Regions><Region><Name>LosSantosCity</Name><Zones><Zone>ALTA</Zone></Zones></Region></Regions>");
        Check(reg["alta"] == "LosSantosCity", "regions parse");
        string stationsXml = Path.Combine(game, @"lspdfr\data\stations.xml");
        if (File.Exists(stationsXml)) Check(DataRules.ParseStations(File.ReadAllText(stationsXml)).Count >= 5, "real stations.xml");
        string citationsXml = Path.Combine(game, @"plugins\LSPDFR\CompuLite\Citations.xml");
        if (File.Exists(citationsXml)) Check(DataRules.ParseCitations(File.ReadAllText(citationsXml)).Count >= 10, "real Citations.xml");

        // IL scanner: a method calling Console.WriteLine references a MemberRef (table 0x0A)
        byte[] il = typeof(RulesTests).GetMethod("Sample", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetMethodBody().GetILAsByteArray();
        Check(IlScan.Tokens(il).Any(t => IlScan.Table(t) == 0x0A), "IL scan finds member refs");
        Check(IlScan.Tokens(new byte[] { 0x00, 0x2A }).Count == 0, "IL scan nop/ret");

        // math
        Rage.Vector3 dir = Rage.MathHelper.ConvertHeadingToDirection(90f);
        Check(Math.Abs(dir.X + 1f) < 1e-4 && Math.Abs(dir.Y) < 1e-4, "heading 90 = west");
        Check(Math.Abs(Rage.MathHelper.ConvertDirectionToHeading(dir) - 90f) < 1e-3, "direction to heading");
        Check(Rage.MathHelper.Clamp(5, 0, 3) == 3 && Rage.MathHelper.Clamp(-1f, 0f, 1f) == 0f, "clamp");
        Rage.Vector3 a1 = new Rage.Vector3(1, 2, 3);
        Check(a1.Around2D(10f).DistanceTo2D(a1) > 9.99f && a1.Around2D(10f).Z == 3f, "around2d keeps Z and distance");

        Console.WriteLine("RulesTests: " + passes + " passed, " + fails + " failed");
        return fails;
    }

    static void Sample() { Console.WriteLine("x"); }
}
