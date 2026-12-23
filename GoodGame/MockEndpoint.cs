using System;
using System.Net;
using System.Net.Sockets;

namespace AtS.GGintegration.GoodGame;

internal static class MockEndpoint
{
    public const int Port = 18765;
    public static readonly IPAddress Address = ReadAddress();
    public static string Host => $"{Address}:{Port}";

    private static IPAddress ReadAddress()
    {
        var host = Environment.GetEnvironmentVariable("ATS_GG_MOCK_HOST");
        if (string.IsNullOrWhiteSpace(host)) return IPAddress.Loopback;
        if (IPAddress.TryParse(host, out var address) && address.AddressFamily == AddressFamily.InterNetwork &&
            !address.Equals(IPAddress.Any)) return address;
        throw new ArgumentException("ATS_GG_MOCK_HOST must be a specific IPv4 address");
    }
}
