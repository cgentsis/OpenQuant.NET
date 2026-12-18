using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using OpenQuant.Models;
using OpenQuant.Providers.InteractiveBrokers;

using Xunit;

#pragma warning disable SA1505 // Opening brace should not be followed by a blank line
namespace OpenQuant.Tests.Providers.InteractiveBrokers
{
public class InteractiveBrokersClientTests
{
    private static readonly IbConnectionInfo DummyConnection = new() { Host = "127.0.0.1", Port = 7496, ClientId = 1 };

    [Fact]
    public async Task Dispose_ThenQuery_ThrowsObjectDisposedException()
    {
        var client = new InteractiveBrokersClient();
        client.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.GetHoldingsAsync(DummyConnection));
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var client = new InteractiveBrokersClient();

        Exception? exception = Record.Exception(() =>
        {
            client.Dispose();
            client.Dispose();
        });

        Assert.Null(exception);
    }

    [Fact]
    public async Task Connect_ToClosedPort_ThrowsInvalidOperationException()
    {
        int port = FindClosedPort();
        using var client = new InteractiveBrokersClient(TimeSpan.FromSeconds(2));
        var connection = new IbConnectionInfo { Host = "127.0.0.1", Port = port, ClientId = 1 };

        InvalidOperationException exception =
            await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetOpenOrdersAsync(connection));

        Assert.Contains("Failed to connect", exception.Message, StringComparison.Ordinal);
    }

    private static int FindClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}
}
