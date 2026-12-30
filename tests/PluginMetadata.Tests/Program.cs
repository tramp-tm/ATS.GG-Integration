using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

// Only Harmony discovery loads assemblies; other modes inspect PE metadata.
internal static class Program
{
    private static int Main(string[] args)
    {
        try { Run(args); return 0; }
        catch (Exception ex) { Console.Error.WriteLine("FAIL: " + ex); return 1; }
    }

    private static void Run(string[] args)
    {
        if (args[0] == "unity-null-types")
        {
            UnityNullMetadataTests.Run(args[1]);
            return;
        }
        if (args[0] == "patch-signatures")
        {
            PatchSignatureTests.Run(args[1], args[2]);
            return;
        }
        if (args[0] == "harmony-discovery")
        {
            HarmonyDiscoveryTests.Run(args[1], args[2], args[3], args[4]);
            return;
        }
        if (args[0] == "negative")
        {
            ReleaseTests.Run(args[1], args[2], args[3]);
            return;
        }
        if (args[0] == "package")
        {
            Package(args[1], args[2], args[3], args[4], args[5]);
            return;
        }
        Inspect(File.ReadAllBytes(args[0]), args.Length > 1 ? args[1] : null, args.Length > 2 && args[2] == "Release");
    }

    internal static void Inspect(byte[] image, string root, bool release)
    {
        using var stream = new MemoryStream(image);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var assembly = reader.GetAssemblyDefinition();
        var attributes = new Dictionary<string, string>();
        var plugins = new List<(string Type, string Guid, string Name, string Version)>();
        var dependencies = 0;
        foreach (var reference in reader.AssemblyReferences)
            Console.WriteLine("Reference " + reader.GetString(reader.GetAssemblyReference(reference).Name));
        Console.WriteLine("Assembly " + reader.GetString(assembly.Name) + " " + assembly.Version);
        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var constructor = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
            if (constructor.Parent.Kind != HandleKind.TypeReference) continue;
            var type = reader.GetTypeReference((TypeReferenceHandle)constructor.Parent);
            if (reader.GetString(type.Namespace) != "System.Reflection") continue;
            var name = reader.GetString(type.Name);
            if (name is not ("AssemblyFileVersionAttribute" or "AssemblyInformationalVersionAttribute" or "AssemblyConfigurationAttribute")) continue;
            var blob = reader.GetBlobReader(attribute.Value);
            if (blob.ReadUInt16() != 1) throw new Exception("Invalid attribute prolog");
            if (!attributes.TryAdd(name, blob.ReadSerializedString())) throw new InvalidDataException("Duplicate " + name);
            Console.WriteLine(name + " " + attributes[name]);
        }
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            foreach (var attributeHandle in type.GetCustomAttributes())
            {
                var attribute = reader.GetCustomAttribute(attributeHandle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
                var constructor = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (constructor.Parent.Kind != HandleKind.TypeReference) continue;
                var attributeType = reader.GetTypeReference((TypeReferenceHandle)constructor.Parent);
                if (reader.GetString(attributeType.Namespace) != "BepInEx") continue;
                var name = reader.GetString(attributeType.Name);
                if (name != "BepInPlugin" && name != "BepInDependency") continue;
                var blob = reader.GetBlobReader(attribute.Value);
                if (blob.ReadUInt16() != 1) throw new Exception("Invalid attribute prolog");
                var guid = blob.ReadSerializedString();
                Console.Write(reader.GetString(type.Name) + " " + name + " " + guid);
                if (name == "BepInPlugin")
                {
                    var title = blob.ReadSerializedString();
                    var version = blob.ReadSerializedString();
                    plugins.Add((reader.GetString(type.Namespace) + "." + reader.GetString(type.Name), guid, title, version));
                    Console.Write(" " + title + " " + version);
                }
                else
                {
                    dependencies++;
                    var signature = reader.GetBlobReader(constructor.Signature);
                    signature.ReadSignatureHeader();
                    if (signature.ReadCompressedInteger() != 2 ||
                        signature.ReadSignatureTypeCode() != SignatureTypeCode.Void ||
                        signature.ReadSignatureTypeCode() != SignatureTypeCode.String ||
                        signature.ReadSignatureTypeCode() != SignatureTypeCode.String)
                        throw new Exception("Dependency must use the GUID/minimum-version constructor (hard dependency)");
                    Console.Write(" " + blob.ReadSerializedString());
                    if (blob.ReadUInt16() != 0)
                        throw new Exception("Unexpected dependency attribute overrides");
                }
                Console.WriteLine();
            }
        }
        if (root == null) return; // Standalone dump of an arbitrary DLL.

        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "manifest.json")));
        var manifest = document.RootElement;
        const string id = "ATS.GG-Integration";
        var expected = manifest.GetProperty("version_number").GetString();
        if (manifest.EnumerateObject().GroupBy(p => p.Name).Any(group => group.Count() != 1) ||
            manifest.GetProperty("name").GetString() != id || !Regex.IsMatch(expected, @"\A(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}\z") ||
            !manifest.GetProperty("dependencies").EnumerateArray().Select(x => x.GetString()).SequenceEqual(["BepInEx-BepInExPack-5.4.2100"]))
            throw new InvalidDataException("Unexpected manifest identity, version or dependencies");
        if (reader.GetString(assembly.Name) != id || assembly.Version.ToString() != expected + ".0" ||
            attributes.GetValueOrDefault("AssemblyFileVersionAttribute") != expected + ".0" ||
            !Regex.IsMatch(attributes.GetValueOrDefault("AssemblyInformationalVersionAttribute") ?? "",
                @"\A" + Regex.Escape(expected) + @"(\+[a-fA-F0-9]{40})?\z"))
            throw new InvalidDataException("Assembly version/identity mismatch");
        if (release && attributes.GetValueOrDefault("AssemblyConfigurationAttribute") != "Release")
            throw new InvalidDataException("Not a Release build");
        if (plugins.Count != 1 || plugins[0] != ("AtS.GGintegration.Plugin", id, id, expected) || dependencies != 0)
            throw new InvalidDataException("BepInPlugin contract mismatch");
        var references = reader.AssemblyReferences.Select(h => reader.GetString(reader.GetAssemblyReference(h).Name));
        if (!new HashSet<string>(references).SetEquals(["netstandard", "BepInEx", "Assembly-CSharp", "0Harmony", "UniRx",
            "UnityEngine.CoreModule", "UnityEngine.UI", "UnityEngine.IMGUIModule", "Newtonsoft.Json",
            "UnityEngine.AnimationModule", "UnityEngine.ImageConversionModule"]))
            throw new InvalidDataException("Unexpected plugin references");
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if (reader.GetString(type.Name) == "TemporaryProbe" || reader.GetString(type.Namespace).StartsWith("Doubles", StringComparison.Ordinal))
                throw new InvalidDataException("Diagnostic launches or doubles in normal build");
        }
        for (var handle = reader.GetNextHandle(default(UserStringHandle)); !handle.IsNil; handle = reader.GetNextHandle(handle))
        {
            var text = reader.GetUserString(handle);
            if (text.StartsWith("[StrikeTrace]", StringComparison.Ordinal) ||
                (text.StartsWith("Strike #", StringComparison.Ordinal) && text.Contains("villager", StringComparison.Ordinal)))
                throw new InvalidDataException("Strike diagnostics in normal build: " + text);
        }
        CheckResources(pe, reader, root);
        Console.WriteLine("PASS: plugin identity, versions, dependencies, resources and normal mode");
    }

    internal static void CheckPackage(string folder, string normal, string root)
    {
        var files = new DirectoryInfo(folder).GetFileSystemInfos();
        if (files.Length != 2 || files.Any(file => file is not FileInfo || file.LinkTarget != null) ||
            !files.Select(file => file.Name).ToHashSet().SetEquals(["ATS.GG-Integration.dll", "manifest.json"]))
            throw new InvalidDataException("Only the plugin DLL and manifest.json are allowed");
        var image = File.ReadAllBytes(Path.Combine(folder, "ATS.GG-Integration.dll"));
        if (!image.SequenceEqual(File.ReadAllBytes(normal)) ||
            !File.ReadAllBytes(Path.Combine(folder, "manifest.json")).SequenceEqual(File.ReadAllBytes(Path.Combine(root, "manifest.json"))))
            throw new InvalidDataException("Package differs from verified inputs");
        Inspect(image, root, true);
    }

    private static void Package(string normal, string root, string destination, string groups, string api)
    {
        const string id = "ATS.GG-Integration";
        var output = Path.GetFullPath(destination);
        var stage = output + ".pending-" + Guid.NewGuid().ToString("N");
        var folder = Directory.CreateDirectory(Path.Combine(stage, id)).FullName;
        try
        {
            File.Copy(normal, Path.Combine(folder, id + ".dll"));
            File.Copy(Path.Combine(root, "manifest.json"), Path.Combine(folder, "manifest.json"));
            CheckPackage(folder, normal, root);
            var hashes = Directory.GetFiles(folder).Order().Select(file =>
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant() + "  " + id + "/" + Path.GetFileName(file));
            File.WriteAllLines(Path.Combine(stage, "SHA256SUMS"), hashes);
            File.WriteAllLines(Path.Combine(stage, "verification.txt"),
                ["Release (normal and test); clean worktree snapshot", "Executed: " + groups,
                 "ATS API: " + api, "Unity, deployment and live payments not tested."]);
            Directory.Move(stage, output);
            Console.WriteLine("Verified release: " + output);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    private static void CheckResources(PEReader pe, MetadataReader reader, string root)
    {
        var expected = new Dictionary<string, string>
        {
            ["GIANT.png"] = "resources/effects/icons/GIANT/GIANT.png",
            ["STRIKE.png"] = "resources/effects/icons/STRIKE/STRIKE.png",
            ["Frame.png"] = "resources/effects/frame/Frame.png"
        };
        var data = pe.GetSectionData(pe.PEHeaders.CorHeader.ResourcesDirectory.RelativeVirtualAddress);
        foreach (var handle in reader.ManifestResources)
        {
            var resource = reader.GetManifestResource(handle);
            var name = reader.GetString(resource.Name);
            if (!resource.Implementation.IsNil || !expected.Remove(name, out var path))
                throw new InvalidDataException("Unexpected resource: " + name);
            var offset = checked((int)resource.Offset);
            var blob = data.GetReader(offset, data.Length - offset);
            var bytes = File.ReadAllBytes(Path.Combine(root, path));
            if (bytes.Length == 0 || blob.ReadInt32() != bytes.Length || !blob.ReadBytes(bytes.Length).SequenceEqual(bytes))
                throw new InvalidDataException("Resource mismatch: " + name);
        }
        if (expected.Count != 0) throw new InvalidDataException("Missing embedded resources");
    }
}
