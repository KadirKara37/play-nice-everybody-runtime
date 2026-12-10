using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace PlayNice
{
    /// <summary>
    /// Temporary guard against a freeze on the loading screen with LuaCsForBarotrauma 1.0.123 / 1.0.124.
    ///
    /// What happens without it: between two campaign rounds the game loads the next round on a worker thread.
    /// LuaCs runs the Lua mods' "roundStart" hooks there, holding its script lock, and a hook that starts a timer
    /// (Timer.Wait / Timer.NextFrame) then waits for the timer list. At the same moment the main thread can be
    /// inside LuaCsTimer.OnUpdate: it holds the timer list while it runs a due timer, and that timer's Lua code
    /// waits for the script lock. Each thread waits for what the other holds; the game stays on the loading
    /// screen for good (seen 2026-12-10, both stacks read from the frozen game).
    ///
    /// What the guard does: a timer that is added from any thread other than the one that runs the timers is not
    /// added on the spot. It is put in a queue, and the timer thread adds it itself at the start of its next
    /// update, through LuaCs's own AddTimer. So the loading thread never waits for the timer list, and nothing
    /// can wait in a circle. A timer keeps its own due time; it is at most one frame late.
    ///
    /// Nothing of LuaCs is copied or replaced, and the guard only works for the LuaCs versions listed next to
    /// "luacs-timer-freeze" in Rules/mod_bridges.xml. With any other version it does nothing.
    /// </summary>
    internal static class LuaCsGuard
    {
        internal const string RuleName = "luacs-timer-freeze";

        private sealed class Waiting
        {
            public object Timer;
            public object Action;
            public MethodInfo Add;
        }

        private static readonly ConcurrentQueue<Waiting> waiting = new ConcurrentQueue<Waiting>();
        private static readonly object gate = new object();
        private static readonly HashSet<string> done = new HashSet<string>();
        private static readonly Dictionary<string, string> versions = new Dictionary<string, string>();
        private static Harmony harmony;
        private static bool listening;
        private static volatile int timerThread;
        private static int queued;
        private static int told;
        [ThreadStatic] private static bool adding;

        /// <summary>How many timers were handed over so far (for the console line and for tests).</summary>
        internal static int Queued => Volatile.Read(ref queued);

        public static void Apply(Harmony harmonyInstance)
        {
            lock (gate)
            {
                harmony = harmonyInstance;
                timerThread = Environment.CurrentManagedThreadId;     // plugins start on the game's main thread
                if (listening) { return; }
                listening = true;
            }
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;   // LuaCs is loaded after this plugin
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) { Offer(assembly); }
        }

        public static void Remove()
        {
            lock (gate)
            {
                if (!listening) { return; }
                listening = false;
            }
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            Offer(args.LoadedAssembly);
        }

        private static void Offer(Assembly assembly)
        {
            try
            {
                if (assembly == null) { return; }
                Type timer = assembly.GetType("Barotrauma.LuaCsTimer", false);
                if (timer == null) { return; }
                string key = assembly.FullName + "|" + assembly.GetHashCode();
                lock (gate)
                {
                    if (harmony == null || !done.Add(key)) { return; }
                }
                // LuaCs does not run from its package folder: its plugin copies its own files to <game>/LuaCs.Temp and
                // loads the working copy from there, where no filelist.xml says which version it is. The copy has the
                // same assembly name as the one in the package folder, which is always loaded first.
                string name = assembly.GetName().Name ?? "";
                string version = ModBridges.VersionNextTo(assembly);
                lock (gate)
                {
                    if (version != null) { versions[name] = version; }
                    else { versions.TryGetValue(name, out version); }
                }
                if (!ModBridges.MadeFor(RuleName, version))
                {
                    if (ModBridges.Has(RuleName))
                    {
                        Say("LuaCs " + (version ?? "(version unknown)") +
                            " is not a version the temporary timer guard was made for; it is left alone (Rules/mod_bridges.xml).");
                    }
                    return;
                }
                string problem = Patch(harmony, timer);
                Say(problem != null
                    ? "LuaCs " + version + " changed inside (" + problem + "); the temporary timer guard does nothing."
                    : "LuaCs " + version + ": timers started from the loading thread are handed to the main thread (temporary guard against a " +
                      "freeze on the loading screen, off as soon as LuaCs is updated; Rules/mod_bridges.xml).");
            }
            catch (Exception e)
            {
                try { RuntimePlugin.Console.AddWarning(RuntimePlugin.Tag + "the LuaCs timer guard could not be applied: " + e.Message); }
                catch (Exception) { }
            }
        }

        /// <summary>Puts the two prefixes on a LuaCsTimer type. Returns null, or what is not as expected.</summary>
        internal static string Patch(Harmony harmonyInstance, Type timer)
        {
            MethodInfo update = AccessTools.DeclaredMethod(timer, "OnUpdate", new[] { typeof(double) });
            MethodInfo add = AccessTools.DeclaredMethod(timer, "AddTimer");
            if (update == null) { return "no OnUpdate(double)"; }
            if (add == null) { return "no AddTimer"; }
            ParameterInfo[] parameters = add.GetParameters();
            if (parameters.Length != 1 || parameters[0].Name != "timedAction" || add.ReturnType != typeof(void) || add.IsStatic)
            {
                return "AddTimer looks different";
            }
            harmonyInstance.Patch(update, prefix: new HarmonyMethod(typeof(LuaCsGuard), nameof(UpdatePrefix)));
            harmonyInstance.Patch(add, prefix: new HarmonyMethod(typeof(LuaCsGuard), nameof(AddPrefix)));
            return null;
        }

        private static void Say(string message)
        {
            try { RuntimePlugin.Console.NewMessage(RuntimePlugin.Tag + message); }
            catch (Exception) { }
        }

        /// <summary>Start of LuaCsTimer.OnUpdate, on the thread that runs the timers: add what the other threads left.</summary>
        public static void UpdatePrefix()
        {
            timerThread = Environment.CurrentManagedThreadId;
            if (waiting.IsEmpty) { return; }
            adding = true;
            try
            {
                while (waiting.TryDequeue(out Waiting item))
                {
                    try { item.Add.Invoke(item.Timer, new[] { item.Action }); }
                    catch (Exception) { /* a timer of a script state that is gone */ }
                }
            }
            finally
            {
                adding = false;
            }
            if (Interlocked.Exchange(ref told, 1) == 0)
            {
                try
                {
                    RuntimePlugin.Console.NewMessage(RuntimePlugin.Tag +
                        "timer guard: a Lua timer was started from the loading thread and added by the main thread instead (shown once).", Color.Gray);
                }
                catch (Exception) { }
            }
        }

        /// <summary>LuaCsTimer.AddTimer: from the timer thread it runs as it is; from any other thread it is queued.</summary>
        public static bool AddPrefix(object __instance, object timedAction, MethodBase __originalMethod)
        {
            if (adding || timedAction == null || Environment.CurrentManagedThreadId == timerThread) { return true; }
            waiting.Enqueue(new Waiting { Timer = __instance, Action = timedAction, Add = (MethodInfo)__originalMethod });
            Interlocked.Increment(ref queued);
            return false;
        }
    }
}
