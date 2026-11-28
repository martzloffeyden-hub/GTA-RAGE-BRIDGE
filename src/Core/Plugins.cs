// Plugin host: loads the real, unmodified LSPDFR plugin DLLs from plugins\LSPDFR (and RPH plugins from plugins\)
// into SHVDN's domain, redirecting their "RagePluginHook" and "LSPD First Response" references to this assembly,
// with a static IL compatibility check and per-plugin crash isolation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LSPD_First_Response.Mod.API;
using Rage;

namespace RageBridge
{
    public static class PluginManager
    {
        public sealed class Info
        {
            public string Name, Path, Status = "pending"; public Assembly Assembly; public int Crashes, Callouts;
            public readonly List<Plugin> Instances = new List<Plugin>(); public bool Disabled, IsLibrary;
            public Compat.Report Compat;
        }

        public static readonly List<Info> All = new List<Info>();
        static readonly List<Action> finalizers = new List<Action>();
        static readonly Dictionary<Assembly, Info> byAssembly = new Dictionary<Assembly, Info>();
        static readonly string[] skipFiles = { "LSPD First Response.dll", "RAGENativeUI.dll" };
        static bool resolverInstalled;

        public static void InstallResolver()
        {
            if (resolverInstalled) return;
            resolverInstalled = true;
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        }

        // RPH plugins reference "RagePluginHook" (the RPH exe) and LSPDFR plugins "LSPD First Response": both are
        // served by this assembly. Other dependencies are looked up next to the plugins and in the game folder.
        static Assembly Resolve(object sender, ResolveEventArgs e)
        {
            string name = new AssemblyName(e.Name).Name;
            if (name == "RagePluginHook" || name == "LSPD First Response" || name == "RagePluginHookSDK") return typeof(PluginManager).Assembly;
            // Some plugins (686Callouts, CalloutInterfaceAPI) also reference SHVDN v3 under its old assembly name.
            if (name == "ScriptHookVDotNet") return typeof(GTA.Script).Assembly;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { if (a.GetName().Name == name) return a; } catch { }
            }
            foreach (string dir in new[] { Paths.LspdfrPlugins, Paths.Plugins, Paths.Game })
            {
                string f = Path.Combine(dir, name + ".dll");
                if (File.Exists(f))
                {
                    try { return Assembly.LoadFrom(f); } catch (Exception ex) { Log.Error("resolve " + name, ex); }
                }
            }
            return null;
        }

        public static void LoadAll()
        {
            InstallResolver();
            if (!Config.LoadThirdPartyPlugins) { Log.Write("Plugins: loading disabled in RageBridge.ini"); return; }
            var files = new List<string>();
            if (Directory.Exists(Paths.LspdfrPlugins)) files.AddRange(Directory.GetFiles(Paths.LspdfrPlugins, "*.dll"));
            if (Directory.Exists(Paths.Plugins)) files.AddRange(Directory.GetFiles(Paths.Plugins, "*.dll").Where(f => !skipFiles.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)));
            foreach (string f in files) Load(f);
        }

        static void Load(string path)
        {
            var info = new Info { Name = Path.GetFileNameWithoutExtension(path), Path = path };
            All.Add(info);
            if (Config.DisabledPlugins.Contains(info.Name)) { info.Disabled = true; info.Status = "disabled (ini)"; return; }
            try
            {
                info.Assembly = Assembly.LoadFrom(path);
                byAssembly[info.Assembly] = info;
                info.Compat = Compat.Analyze(info.Assembly);
                Type[] types;
                try { types = info.Assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
                var pluginTypes = types.Where(t => typeof(Plugin).IsAssignableFrom(t) && !t.IsAbstract).ToList();
                if (pluginTypes.Count == 0)
                {
                    if (TryRphEntryPoint(info, types)) return;
                    info.IsLibrary = true; info.Status = "bibliotheque";
                    return;
                }
                foreach (Type t in pluginTypes)
                {
                    Type pt = t;
                    // constructor and Initialize both run in the plugin's fiber: either may wait on the game
                    var f = new GameFiber(() =>
                    {
                        Plugin p = null;
                        try
                        {
                            p = (Plugin)Activator.CreateInstance(pt, true);
                            lock (info.Instances) info.Instances.Add(p);
                            p.Initialize();
                            info.Status = "loaded";
                            Log.Write("Plugin initialized: " + info.Name + " (" + pt.FullName + ")");
                        }
                        catch (Exception ex) { if (p != null) p.exceptionOccured = true; info.Status = "error during initialization"; Log.Error("Initialize " + info.Name, ex); ReportCrash(info.Name, ex); }
                    }, info.Name + " main");
                    f.OwnerPlugin = info.Name;
                    f.Start();
                }
            }
            catch (Exception ex) { info.Status = "error during loading"; Log.Error("load " + path, ex); }
        }

        // Plain RPH plugins: [assembly: Rage.Attributes.Plugin(EntryPoint = "Ns.Class.Method")] or a static
        // EntryPoint.Main(), started in their own fiber like RPH does.
        static bool TryRphEntryPoint(Info info, Type[] types)
        {
            MethodInfo main = null;
            var attr = info.Assembly.GetCustomAttributes(typeof(Rage.Attributes.PluginAttribute), false).OfType<Rage.Attributes.PluginAttribute>().FirstOrDefault();
            if (attr != null && !string.IsNullOrEmpty(attr.EntryPoint))
            {
                int dot = attr.EntryPoint.LastIndexOf('.');
                Type t = dot > 0 ? info.Assembly.GetType(attr.EntryPoint.Substring(0, dot)) : null;
                if (t != null) main = t.GetMethod(attr.EntryPoint.Substring(dot + 1), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            }
            if (main == null)
            {
                Type ep = types.FirstOrDefault(t => t.Name == "EntryPoint");
                if (ep != null) main = ep.GetMethod("Main", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            }
            if (main == null) return false;
            var m = main;
            var f = new GameFiber(() =>
            {
                try { info.Status = "loaded (RPH)"; m.Invoke(null, null); }
                catch (TargetInvocationException ex) { if (!(ex.InnerException is Fibers.FiberAbortedException)) { Log.Error("RPH plugin " + info.Name, ex.InnerException ?? ex); ReportCrash(info.Name, ex); } }
            }, info.Name + " main");
            f.OwnerPlugin = info.Name;
            f.Start();
            return true;
        }

        public static string NameOf(Assembly a) { Info i; return a != null && byAssembly.TryGetValue(a, out i) ? i.Name : (a == null ? null : a.GetName().Name); }
        public static string OwnerOf(MethodInfo m) { return m == null || m.DeclaringType == null ? null : NameOf(m.DeclaringType.Assembly); }
        public static Assembly[] LoadedAssemblies() { return All.Where(i => i.Assembly != null && !i.Disabled).Select(i => i.Assembly).ToArray(); }
        public static void AddFinalizer(Action a) { if (a != null) finalizers.Add(a); }

        public static void ReportCrash(string plugin, Exception e)
        {
            if (plugin == null) return;
            Info info = All.FirstOrDefault(i => i.Name == plugin);
            if (info == null || info.Disabled) return;
            info.Crashes++;
            if (info.Crashes < Config.MaxPluginCrashes) return;
            info.Disabled = true;
            info.Status = "disabled after " + info.Crashes + " errors";
            Fibers.AbortOwnedBy(plugin);
            foreach (Plugin p in info.Instances) { try { p.Finally(); } catch { } }
            foreach (var c in CalloutEngine.Registered.Where(c => c.Plugin == plugin)) { c.Disabled = true; c.Problem = "plugin disabled"; }
            Game.DisplayNotification("~o~Rage Bridge~s~: the plugin ~y~" + plugin + "~s~ was isolated after several errors (see RageBridge.log).");
        }

        public static void RaiseDuty(bool onDuty)
        {
            Functions.RaiseDuty(onDuty);
            foreach (Info i in All.Where(x => !x.Disabled)) i.Callouts = CalloutEngine.Registered.Count(c => c.Plugin == i.Name);
        }

        public static void Shutdown()
        {
            foreach (Info i in All)
                foreach (Plugin p in i.Instances)
                    try { p.Finally(); } catch (Exception e) { Log.Error("Finally " + i.Name, e); }
            foreach (Action a in finalizers) try { a(); } catch { }
        }
    }

    // Static compatibility check: resolve every member reference each type's IL uses. A reference into the
    // bridge's own Rage/LSPDFR surface that does not resolve is a real gap (the callout is disabled up front); a
    // missing optional third-party plugin (StopThePed, UltimateBackup...) is only reported, since plugins guard those.
    public static class Compat
    {
        public sealed class Report
        {
            public int Methods, Refs, BridgeGaps, OptionalGaps;
            public readonly SortedSet<string> Gaps = new SortedSet<string>();
            public readonly SortedSet<string> Optional = new SortedSet<string>();
            public readonly Dictionary<Type, string> TypeGaps = new Dictionary<Type, string>();
        }
        static readonly Dictionary<Assembly, Report> cache = new Dictionary<Assembly, Report>();

        public static Report Analyze(Assembly a)
        {
            Report r;
            if (cache.TryGetValue(a, out r)) return r;
            r = new Report();
            cache[a] = r;
            Type[] types;
            try { types = a.GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); foreach (var le in ex.LoaderExceptions) Classify(r, le, null); }
            Module mod = a.ManifestModule;
            const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (Type t in types)
            {
                IEnumerable<MethodBase> methods;
                try { methods = t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)).ToList(); }
                catch (Exception ex) { Classify(r, ex, t); continue; }
                foreach (MethodBase m in methods)
                {
                    byte[] il;
                    try { MethodBody body = m.GetMethodBody(); il = body == null ? null : body.GetILAsByteArray(); } catch { continue; }
                    if (il == null) continue;
                    r.Methods++;
                    Type[] ta = t.IsGenericType ? t.GetGenericArguments() : null;
                    Type[] ma = m.IsGenericMethod ? m.GetGenericArguments() : null;
                    foreach (int tok in IlScan.Tokens(il))
                    {
                        int table = IlScan.Table(tok);
                        if (table != 0x0A && table != 0x01 && table != 0x1B && table != 0x2B) continue;
                        r.Refs++;
                        try { mod.ResolveMember(tok, ta, ma); }
                        catch (ArgumentException) { }
                        catch (Exception ex) { Classify(r, ex, t); }
                    }
                }
            }
            return r;
        }

        static void Classify(Report r, Exception ex, Type owner)
        {
            string msg = ex.Message ?? "";
            bool bridge = msg.Contains("Rage.") || msg.Contains("LSPD_First_Response") || msg.Contains("'RageBridge") || msg.Contains("RagePluginHook");
            bool optional = ex is FileNotFoundException || ex is FileLoadException || (!bridge && ex is TypeLoadException);
            string key = ex.GetType().Name + ": " + msg.Split('\n')[0];
            if (bridge && !optional)
            {
                r.Gaps.Add(key); r.BridgeGaps++;
                for (Type t = owner; t != null; t = t.DeclaringType) if (!r.TypeGaps.ContainsKey(t)) r.TypeGaps[t] = key;
            }
            else { r.Optional.Add(key); r.OptionalGaps++; }
        }

        // Null when the callout type (and its nested compiler-generated types) only uses supported members.
        public static string GapFor(Type t)
        {
            Report r = Analyze(t.Assembly);
            string gap;
            return r.TypeGaps.TryGetValue(t, out gap) ? gap : null;
        }
    }
}
