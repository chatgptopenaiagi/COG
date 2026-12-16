using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Cog.LiveTests;

// A single fixed Responses API turn on loopback. No prompts, account data or
// request bodies are logged. No credentials, model download or cloud turn.
internal sealed class Fixture : IAsyncDisposable
{
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource stop = new();
    readonly Task loop;
    public string BaseUrl => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/v1";
    public int Turns { get; private set; }

    public Fixture()
    {
        listener.Start();
        loop = Serve(stop.Token);
    }

    async Task Serve(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            await using var stream = client.GetStream();
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            requestTimeout.CancelAfter(TimeSpan.FromSeconds(8));
            try { await Reply(stream, requestTimeout.Token); }
            catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
        }
    }

    async Task Reply(NetworkStream stream, CancellationToken token)
    {
        var header = new byte[16384];
        int offset = 0;
        while (offset < header.Length)
        {
            int read = await stream.ReadAsync(header.AsMemory(offset, 1), token);
            if (read == 0) return;
            offset++;
            if (offset > 3 && header.AsSpan(offset-4,4).SequenceEqual("\r\n\r\n"u8)) break;
        }
        var rows = Encoding.ASCII.GetString(header, 0, offset).Split("\r\n");
        var length = rows.FirstOrDefault(s=>s.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
        if (!rows[0].StartsWith("POST /v1/responses ") ||
            rows.Any(l=>l.StartsWith("Authorization:",StringComparison.OrdinalIgnoreCase)) ||
            length == null || !int.TryParse(length[15..], out var size) || size is < 1 or > 4_194_304)
        {
            await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray(),token);
            return;
        }
        await stream.ReadExactlyAsync(new byte[size], token);
        var id = "resp_cog" + ++Turns;
        var item = new {
            id = "msg_cog" + Turns, type = "message", role = "assistant", status = "completed",
            content = new[] { new {type="output_text",text="COG_FIXTURE_OK", annotations=Array.Empty<string>()} }
        };
        var events = new StringBuilder();
        void Event(object data) => events.Append("data: ").Append(JsonSerializer.Serialize(data)).Append("\n\n");
        Event(new {type="response.created", response=new {id}});
        Event(new {type="response.output_item.added",output_index=0,item=new {
            id = item.id, type="message", role="assistant", status="in_progress", content=Array.Empty<string>() }});
        Event(new {type="response.output_text.delta",item_id=item.id,output_index=0,content_index=0,delta="COG_FIXTURE_OK"});
        Event(new {type="response.output_item.done",output_index=0,item});
        Event(new {type="response.completed",response=new {
            id,status="completed",output=new[]{item},usage=new {input_tokens=1,output_tokens=1,total_tokens=2} }});
        var body = Encoding.UTF8.GetBytes(events.ToString());
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\nContent-Length: "+body.Length+"\r\n\r\n"),token);
        await stream.WriteAsync(body,token);
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        try { await loop; }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException) { }
        stop.Dispose();
    }
}
