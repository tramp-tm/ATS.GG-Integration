internal record Prices(string Channel, Dictionary<string, int> Actions)
{
    public static Prices Read(string path)
    {
        string section = "", channel = "";
        var actions = new Dictionary<string, int>();
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
            if (line.StartsWith("[")) { section = line; continue; }
            var parts = line.Split("=", 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2) continue;
            if (section == "[GoodGame]" && parts[0] == "ChannelId") channel = parts[1];
            if (section == "[Actions]" && parts[0].Length > 0)
                actions[parts[0]] = int.TryParse(parts[1], out var price) ? price : 0;
        }
        if (channel.Length == 0 || !channel.All(char.IsAsciiDigit) || actions.Count == 0)
            throw new InvalidDataException("Проверьте [GoodGame] ChannelId и [Actions] в файле настроек.");
        return new(channel, actions);
    }
}
