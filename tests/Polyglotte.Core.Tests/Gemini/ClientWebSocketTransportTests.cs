using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Polyglotte.Core.Gemini;

namespace Polyglotte.Core.Tests.Gemini;

public class ClientWebSocketTransportTests
{
    private static string FreeUrl()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return $"http://localhost:{port}/";
    }

    private static async Task RunAsync(Func<WebSocket, Task> server, Func<ClientWebSocketTransport, Task> client)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var prefix = FreeUrl();
        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            await server(ws);
            try { await ws.ReceiveAsync(new byte[16], cts.Token); } catch (WebSocketException) { }
            ws.Dispose();
        });
        await using var t = new ClientWebSocketTransport();
        await t.ConnectAsync(new Uri(prefix.Replace("http://", "ws://")),
            new Dictionary<string, string> { ["x-test"] = "1" }, cts.Token);
        await client(t);
        await serverTask.WaitAsync(cts.Token);
    }

    [Fact]
    public async Task ReceiveAsync_ReassemblesFragmentedBinaryFrames()
    {
        const string json = "{\"serverContent\":{\"text\":\"héllo wörld\"}}";
        var bytes = Encoding.UTF8.GetBytes(json);
        var cut1 = 7;
        var cut2 = 21; // coupe au milieu d'un caractère multi-octets possible : OK, on réassemble avant décodage
        string? received = null;
        await RunAsync(async ws =>
        {
            var ct = CancellationToken.None;
            await ws.SendAsync(bytes.AsMemory(0, cut1), WebSocketMessageType.Binary, false, ct);
            await ws.SendAsync(bytes.AsMemory(cut1, cut2 - cut1), WebSocketMessageType.Binary, false, ct);
            await ws.SendAsync(bytes.AsMemory(cut2), WebSocketMessageType.Binary, true, ct);
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "fin", ct);
        }, async t =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            received = await t.ReceiveAsync(cts.Token);
            Assert.Null(await t.ReceiveAsync(cts.Token)); // drainage de la fermeture
        });
        Assert.Equal(json, received);
    }

    [Fact]
    public async Task ReceiveAsync_ServerClose_ReturnsNullAndRecordsReason()
    {
        string? msg = "x";
        string? desc = null;
        await RunAsync(async ws =>
        {
            await ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "bad key", CancellationToken.None);
        }, async t =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            msg = await t.ReceiveAsync(cts.Token);
            desc = t.CloseDescription;
        });
        Assert.Null(msg);
        Assert.Equal("code=1008 bad key", desc);
    }

    [Fact]
    public async Task SendAsync_SendsTextFrame()
    {
        string? got = null;
        WebSocketMessageType? type = null;
        await RunAsync(async ws =>
        {
            var buf = new byte[256];
            var r = await ws.ReceiveAsync(buf, CancellationToken.None);
            type = r.MessageType;
            got = Encoding.UTF8.GetString(buf, 0, r.Count);
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        }, async t =>
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await t.SendAsync("{\"a\":1}", cts.Token);
            await t.ReceiveAsync(cts.Token);
        });
        Assert.Equal(WebSocketMessageType.Text, type);
        Assert.Equal("{\"a\":1}", got);
    }
}
