// BindCheck: offline proof that the installed LSPDFR plugins bind to RageBridge.dll instead of RAGE Plugin Hook.
// Loads each plugin with the bridge's own resolver, resolves every member reference (Compat.Analyze) and JIT-compiles
// every method (catches signature/enum-width mismatches). Exit code = number of bridge API gaps (0 = pass).
// Usage: BindCheck.exe <gameDir> <reportPath>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using LSPD_First_Response.Mod.Callouts;
using RageBridge;

static class BindCheck
{
    static int Main(string[] args)
    {
        string game = args[0], reportPath = args[1];
        Paths.SetGame(game);
        PluginManager.InstallResolver();
        var files = new List<string>();
        files.AddRange(Directory.GetFiles(Paths.LspdfrPlugins, "*.dll"));
        foreach (string lib in new[] { "RAGENativeUI.dll", "PyroCommon.dll", "CalloutInterfaceAPI.dll" })
            if (File.Exists(Path.Combine(game, lib))) files.Add(Path.Combine(game, lib));

        var sb = new StringBuilder();
        int gaps = 0, totalCallouts = 0, okCallouts = 0, jitOk = 0, jitFail = 0;
        foreach (string f in files)
        {
            string name = Path.GetFileNameWithoutExtension(f);
            Assembly a;
            try { a = Assembly.LoadFrom(f); }
            catch (Exception e) { sb.AppendLine("## " + name + "  LOAD FAILED: " + e.Message); continue; }
            Compat.Report r = Compat.Analyze(a);
            gaps += r.BridgeGaps;
            Type[] types;
            try { types = a.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); }

            int jo = 0, jf = 0; var jitErrors = new SortedSet<string>();
            const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (Type t in types)
            {
                if (t.ContainsGenericParameters) continue;
                MethodBase[] ms;
                try { ms = t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)).ToArray(); } catch { continue; }
                foreach (MethodBase m in ms)
                {
                    if (m.IsAbstract || m.ContainsGenericParameters) continue;
                    try { if (m.GetMethodBody() == null) continue; }
                    catch (Exception e) { jitErrors.Add("(optionnel) " + e.GetType().Name + ": " + (e.Message ?? "").Split('\n')[0]); continue; }
                    try { RuntimeHelpers.PrepareMethod(m.MethodHandle); jo++; }
                    catch (Exception e)
                    {
                        Exception x = e is TypeInitializationException && e.InnerException != null ? e.InnerException : e;
                        string msg = x.GetType().Name + ": " + (x.Message ?? "").Split('\n')[0];
                        bool bridge = msg.Contains("Rage.") || msg.Contains("LSPD_First_Response") || x is InvalidProgramException;
                        if (bridge) { jf++; jitErrors.Add(msg); } else jitErrors.Add("(optionnel) " + msg);
                    }
                }
            }
            jitOk += jo; jitFail += jf; gaps += jf;

            var callouts = types.Where(t => typeof(Callout).IsAssignableFrom(t) && !t.IsAbstract).ToList();
            int ok = callouts.Count(t => Compat.GapFor(t) == null);
            totalCallouts += callouts.Count; okCallouts += ok;
            sb.AppendLine("## " + name + "  methodes=" + r.Methods + " refs=" + r.Refs + " bridge_gaps=" + r.BridgeGaps + " deps_optionnelles=" + r.OptionalGaps
                + " jit_ok=" + jo + " jit_ko=" + jf + " callouts=" + ok + "/" + callouts.Count);
            foreach (string g in r.Gaps) sb.AppendLine("   GAP  " + g);
            foreach (string g in jitErrors.Take(12)) sb.AppendLine("   JIT    " + g);
            foreach (string o in r.Optional.Take(6)) sb.AppendLine("   option " + o);
            foreach (Type c in callouts)
            {
                var info = (CalloutInfoAttribute)Attribute.GetCustomAttribute(c, typeof(CalloutInfoAttribute));
                string gap = Compat.GapFor(c);
                sb.AppendLine("   " + (gap == null ? "OK   " : "KO   ") + (info != null ? info.Name : c.Name) + (gap != null ? "  <- " + gap : ""));
            }
        }
        string head = "BindCheck " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  plugins=" + files.Count + "  callouts_ok=" + okCallouts + "/" + totalCallouts
            + "  jit_ok=" + jitOk + "  jit_ko=" + jitFail + "  bridge_gaps=" + gaps;
        File.WriteAllText(reportPath, head + Environment.NewLine + sb);
        Console.WriteLine(head);
        return gaps;
    }
}
