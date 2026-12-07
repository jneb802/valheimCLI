using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace valheimCLI;

// Opt-in call counter for any mod or game method, with frame timings for the same window.
// Use it to measure how often a feature runs its checks during a workload.
internal static class CallCountCommands
{
    private static readonly Harmony Patches = new("valheimCLI.call-count");
    private static readonly Dictionary<MethodBase, long> Counts = new();
    private static readonly List<float> Frames = new();
    private static bool active;
    private static long started;

    internal static void Register()
    {
        new Terminal.ConsoleCommand("cli_call_count",
            "Count calls and record frame times: start <Namespace.Type:Method>... | reset | status | stop", args =>
            {
                try
                {
                    string action = args.Length > 1 ? args[1] : "status";
                    if (action == "start")
                    {
                        if (args.Length < 3) throw new ArgumentException("Give at least one Namespace.Type:Method.");
                        Stop();
                        try
                        {
                            for (int index = 2; index < args.Length; index++) Patch(args[index]);
                            active = true;
                        }
                        catch { Stop(); throw; }
                        Reset();
                    }
                    else if (action == "reset") Reset();
                    else if (action != "status" && action != "stop") throw new ArgumentException("Use start, reset, status, or stop.");
                    foreach (string line in Status()) args.Context.AddString(line);
                    if (action == "stop") Stop();
                }
                catch (Exception exception) { args.Context.AddString("ERROR: " + exception.GetBaseException().Message); }
            }, isCheat: true);
    }

    internal static void Update()
    {
        if (active && Frames.Count < 600000) Frames.Add(Time.unscaledDeltaTime * 1000f);
    }

    internal static void Shutdown() => Stop();

    private static void Patch(string target)
    {
        int colon = target.LastIndexOf(':');
        if (colon <= 0 || colon == target.Length - 1) throw new ArgumentException($"Expected Namespace.Type:Method, got {target}.");
        string typeName = target.Substring(0, colon), methodName = target.Substring(colon + 1);
        Type type = AccessTools.TypeByName(typeName) ?? throw new TypeLoadException($"Type {typeName} not found.");
        MethodInfo[] methods = AccessTools.GetDeclaredMethods(type).Where(method => method.Name == methodName && !method.IsAbstract).ToArray();
        if (methods.Length == 0) throw new MissingMethodException(typeName, methodName);
        HarmonyMethod prefix = new(typeof(CallCountCommands), nameof(Count));
        foreach (MethodInfo method in methods)
        {
            Patches.Patch(method, prefix: prefix);
            Counts[method] = 0;
        }
    }

    private static void Count(MethodBase __originalMethod)
    {
        if (Counts.TryGetValue(__originalMethod, out long count)) Counts[__originalMethod] = count + 1;
    }

    private static void Reset()
    {
        foreach (MethodBase method in Counts.Keys.ToList()) Counts[method] = 0;
        Frames.Clear();
        started = Stopwatch.GetTimestamp();
    }

    private static void Stop()
    {
        Patches.UnpatchSelf();
        Counts.Clear();
        active = false;
    }

    private static IEnumerable<string> Status()
    {
        double elapsed = started == 0 ? 0 : (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
        float[] sorted = Frames.OrderBy(value => value).ToArray();
        float Percentile(float fraction) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * fraction))];
        double average = sorted.Length == 0 ? 0 : sorted.Average();
        yield return FormattableString.Invariant(
            $"active={active} elapsedSeconds={elapsed:F3} frames={sorted.Length} frameAvgMs={average:F3} frameP50Ms={Percentile(0.5f):F3} frameP95Ms={Percentile(0.95f):F3} frameP99Ms={Percentile(0.99f):F3} frameMaxMs={(sorted.Length == 0 ? 0 : sorted[sorted.Length - 1]):F3}");
        foreach (KeyValuePair<MethodBase, long> entry in Counts.OrderBy(entry => entry.Key.DeclaringType?.FullName).ThenBy(entry => entry.Key.Name))
            yield return FormattableString.Invariant($"calls {entry.Key.DeclaringType?.FullName}:{entry.Key.Name}({entry.Key.GetParameters().Length})={entry.Value}");
    }
}
