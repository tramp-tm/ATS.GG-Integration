using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

internal static class Contracts
{
    private static object Read(object value, string key) => value?.GetType().GetProperty(key)?.GetValue(value);
    private static string Format(object value) => value is IEnumerable<string>
        ? string.Join("|", (IEnumerable<string>)value) : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static IEnumerable<string> Rows(Type definitions, bool test)
    {
        var catalog = definitions.GetField("Catalog", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var saved = catalog.GetType().GetMethod("Saved");
        yield return "Model\tSeconds\tContext\tCategory\tRandom\tRepeat\tF8\tIconOrDonor\tStat\tTargets\tAmount\tInterval\tChildren\tLaunch";
        foreach (var entry in ((IEnumerable)Read(catalog, "Entries")).Cast<object>()
            .OrderBy(e => (string)Read(Read(e, "Definition"), "Name"), StringComparer.Ordinal))
        {
            var def = Read(entry, "Definition");
            var name = (string)Read(def, "Name");
            if (saved.Invoke(catalog, new object[] { name }) != entry) throw new InvalidDataException(name);
            var spec = Read(entry, "Modifier");
            var start = (bool)Read(def, "CanStart");
            var policy = start ? "current" : "retired";
            if (new[] { "Giant", "Production", "WorkshopTempo", "Probe" }.Any(id => name == "ATS.GG-Integration." + id + ".v1"))
            {
                if (start != test) throw new InvalidDataException(name);
                policy = "test-only";
            }
            yield return string.Join("\t", new object[] { name, Read(def, "Seconds"), Read(def, "Context"),
                Read(entry, "Category"), Read(entry, "Random"), Read(entry, "Repeat"), Read(entry, "Number"),
                Read(Read(entry, "Presentation"), "Icon"), Read(spec, "Stat"), Read(spec, "Keys"),
                Read(spec, "Amount") ?? Read(entry, "Amount"), Read(entry, "Interval"), Read(entry, "Children"), policy }.Select(Format));
        }
    }

    internal static void Verify(Type definitions, bool test)
    {
        var expected = File.ReadAllLines("models.tsv");
        var actual = Rows(definitions, test).ToArray();
        const string strike = "ATS.GG-Integration.Strike.v1\t180\tNone\tDebuff\tFalse\tRefresh\t\tSTRIKE.png\t\t\t\t\t\tcurrent";
        if (actual.Count(row => row == strike) != 1) throw new InvalidDataException("Strike model changed");
        actual = actual.Where(row => row != strike).ToArray();
        if (!expected.SequenceEqual(actual)) throw new InvalidDataException("Saved models changed: " +
            expected.Except(actual).FirstOrDefault() + " -> " + actual.Except(expected).FirstOrDefault());
    }

#if EXPORT_CONTRACTS
    private static void Main(string[] args)
    {
        var definitions = Assembly.LoadFrom("ATS.GG-Integration.dll").GetType("AtS.GGintegration.TemporaryDefinitions", true);
        using (var output = new StreamWriter(File.Open(args[0], FileMode.CreateNew)))
            foreach (var line in Rows(definitions, true)) output.WriteLine(line);
    }
#endif
}
