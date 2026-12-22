using System;
using System.Threading;
using System.Threading.Tasks;

namespace AtS.GGintegration.GoodGame;

internal interface IChatSocket : IDisposable
{
    Task ConnectAsync(CancellationToken token);
    Task SendAsync(string json, CancellationToken token);
    Task<string?> ReceiveAsync(CancellationToken token);
}
