using System;
using System.IO;
using System.Linq;
using System.Reflection;

internal static class HarmonyDiscoveryTests
{
    // Deliberately broken fixture proves that the actual library detects convention-based hooks.
    private class CollisionFixture
    {
        private void Cleanup() { }
    }

    internal static void Run(string harmonyPath, string pluginPath, string loaderPath, string managed)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            var path = Path.Combine(managed, new AssemblyName(args.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Assembly.LoadFrom(loaderPath);
        var harmony = Assembly.LoadFrom(harmonyPath);
        var discover = harmony.GetType("HarmonyLib.PatchTools", true)
            .GetMethod("GetPatchMethod", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo Find(Type type, string name) => (MethodInfo)discover.Invoke(null,
            new object[] { type, "HarmonyLib.Harmony" + name });
        var collision = Find(typeof(CollisionFixture), "Cleanup");
        if (collision == null || collision.IsStatic) throw new Exception("Collision fixture was not discovered");
        try
        {
            collision.Invoke(null, Array.Empty<object>());
            throw new Exception("Instance hook unexpectedly accepted a null target");
        }
        catch (TargetException)
        {
            Console.WriteLine("PASS: real Harmony discovery reproduces the non-static Cleanup collision");
        }

        var plugin = Assembly.LoadFrom(pluginPath).GetType("AtS.GGintegration.Plugin", true);
        var patches = harmony.GetType("HarmonyLib.PatchTools", true)
            .GetMethod("GetPatchMethods", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        var discovered = (System.Collections.ICollection)patches.Invoke(null, new object[] { plugin, false });
        var names = discovered.Cast<object>().Select(patch =>
        {
            var fields = patch.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var field = fields.SingleOrDefault(f => f.FieldType.FullName == "HarmonyLib.HarmonyMethod")
                ?? throw new Exception("Unexpected Harmony descriptor: " + patch.GetType() + " " + string.Join(", ", fields.Select(f => f.ToString())));
            var info = field.GetValue(patch);
            return ((MethodInfo)info.GetType().GetField("method").GetValue(info)).Name;
        }).OrderBy(name => name).ToArray();
        if (!names.SequenceEqual(new[] { "GiantsCapacity", "GiantsProduction", "GiantsSpeed", "HookEveryGameStart", "HookEveryGameStop", "LimitCornerstoneControls", "PreserveTemporaryExtension", "RegisterTemporaryEffects", "RestoreCornerstoneControls", "RestoreStrikeTask", "SetTemporaryFrame" }))
            throw new Exception("Unexpected Harmony patches: " + string.Join(", ", names));
        Console.WriteLine($"PASS: HarmonyX {harmony.GetName().Version} discovered {string.Join(", ", names)}");
        foreach (var name in new[] { "Prepare", "Cleanup", "TargetMethod", "TargetMethods" })
        {
            var method = Find(plugin, name);
            if (method != null)
                throw new Exception("Unintended Harmony auxiliary hook: " + method.DeclaringType.FullName + "." + method.Name);
        }
        Console.WriteLine("PASS: Plugin lifecycle helpers are not discovered as Harmony auxiliary hooks");
    }
}
