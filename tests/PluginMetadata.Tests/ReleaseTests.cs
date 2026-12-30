using System;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class ReleaseTests
{
    private static void Reject(string scenario, Action check)
    {
        try { check(); }
        catch (InvalidDataException ex)
        {
            Console.WriteLine($"PASS: rejected {scenario}: {ex.Message}");
            return;
        }
        throw new Exception("Accepted invalid release: " + scenario);
    }

    public static void Run(string normal, string test, string root)
    {
        var image = File.ReadAllBytes(normal);
        Program.Inspect(image, root, true);
        Reject("test build", () => Program.Inspect(File.ReadAllBytes(test), root, true));

        // Change just one byte in a copy of the actual PE, never the build output.
        void Corrupt(string scenario, string token, int offset = 0)
        {
            var copy = (byte[])image.Clone();
            var index = copy.AsSpan().IndexOf(Encoding.UTF8.GetBytes(token));
            if (index < 0) throw new Exception("Missing mutation fixture: " + scenario);
            copy[index + offset] ^= 1;
            Reject(scenario, () => Program.Inspect(copy, root, true));
        }

        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "manifest.json")));
        var version = manifest.RootElement.GetProperty("version_number").GetString();
        const string id = "ATS.GG-Integration";
        var field = (char)id.Length + id;
        Corrupt("plugin GUID", field + field, 1);
        Corrupt("plugin version", field + field + (char)version.Length + version, field.Length * 2 + 1);
        Corrupt("plugin attribute", "BepInPlugin");
        Corrupt("file version", "AssemblyFileVersionAttribute");
        Corrupt("embedded resource", "GIANT.png");

        var profile = Directory.CreateTempSubdirectory("ats-profile-");
        try
        {
            var folder = profile.CreateSubdirectory("plugins/ATS.GG-Integration").FullName;
            File.Copy(normal, Path.Combine(folder, "ATS.GG-Integration.dll"));
            var json = Path.Combine(folder, "manifest.json");
            File.Copy(Path.Combine(root, "manifest.json"), json);
            void Validate() => Program.CheckPackage(folder, normal, root);
            Validate();
            foreach (var extra in new[] { "Assembly-CSharp.dll", "Doubles.dll", "Local.props" })
            {
                var path = Path.Combine(folder, extra);
                File.WriteAllBytes(path, []);
                Reject(extra, Validate);
                File.Delete(path);
            }
            File.WriteAllText(json, "{}");
            Reject("substituted manifest", Validate);
            File.Delete(json);
            Reject("missing manifest", Validate);
        }
        finally { profile.Delete(true); }
    }
}
