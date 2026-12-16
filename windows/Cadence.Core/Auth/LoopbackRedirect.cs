using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Cadence.Core.Auth;

/// <summary>
/// Where Google sends the browser back after sign-in, for apps that can't claim a URL scheme:
/// a small server on this PC's loopback address, on a port Windows picks, which takes the one
/// redirect and closes. Google's "Desktop app" OAuth clients accept any loopback port.
/// A plain socket rather than HttpListener, which needs a URL reservation outside localhost.
/// </summary>
public sealed class LoopbackRedirect : IDisposable
{
    private const int MaxRequestBytes = 16 * 1024;
    private const string Connected = "Cadence is connected to your YouTube account. You can close this tab.";
    private const string NotConnected = "Cadence wasn't connected. You can close this tab and try again in Cadence.";

    private readonly TcpListener _listener;

    private LoopbackRedirect(TcpListener listener)
    {
        _listener = listener;
        RedirectUri = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
    }

    /// <summary>The redirect URI to give Google, such as <c>http://127.0.0.1:52817</c>.</summary>
    public string RedirectUri { get; }

    /// <summary>Starts listening on the loopback address only, so nothing else on the network can reach it.</summary>
    public static LoopbackRedirect Start()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new LoopbackRedirect(listener);
    }

    /// <summary>The redirect's query parameters, once the browser comes back with a code or an error.</summary>
    public async Task<IReadOnlyDictionary<string, string>> WaitAsync(CancellationToken cancellation)
    {
        while (true)
        {
            using var connection = await _listener.AcceptTcpClientAsync(cancellation);
            var parameters = await ReceiveAsync(connection.GetStream(), cancellation);
            if (parameters is not null) return parameters;
        }
    }

    /// <summary>Answers one request. Browsers also ask for /favicon.ico and the like; only the
    /// redirect itself counts.</summary>
    private static async Task<IReadOnlyDictionary<string, string>?> ReceiveAsync(NetworkStream stream, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        string? target;
        try
        {
            target = await ReadRequestTargetAsync(stream, timeout.Token);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException && !cancellation.IsCancellationRequested)
        {
            return null;
        }
        var parameters = target is null ? null : Parse(target);
        if (parameters is null || !(parameters.ContainsKey("code") || parameters.ContainsKey("error")))
        {
            await WriteAsync(stream, "404 Not Found", null, cancellation);
            return null;
        }
        await WriteAsync(stream, "200 OK", Page(parameters.ContainsKey("code") ? Connected : NotConnected), cancellation);
        return parameters;
    }

    /// <summary>The path and query of a GET request: "/?code=…" from "GET /?code=… HTTP/1.1".</summary>
    private static async Task<string?> ReadRequestTargetAsync(NetworkStream stream, CancellationToken cancellation)
    {
        var buffer = new byte[MaxRequestBytes];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancellation);
            if (read == 0) break;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        var text = Encoding.ASCII.GetString(buffer, 0, length);
        var requestLine = text.Split("\r\n", 2)[0].Split(' ');
        return requestLine is ["GET", var target, ..] ? target : null;
    }

    private static async Task WriteAsync(NetworkStream stream, string status, string? html, CancellationToken cancellation)
    {
        var body = html is null ? [] : Encoding.UTF8.GetBytes(html);
        var head = $"HTTP/1.1 {status}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n" +
            (html is null ? "" : "Content-Type: text/html; charset=utf-8\r\n") + "\r\n";
        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellation);
            await stream.WriteAsync(body, cancellation);
        }
        catch (IOException)
        {
            // The browser went away; the parameters still count.
        }
    }

    /// <summary>The query parameters of "/" (the redirect URI's only path), or null for any other path.</summary>
    internal static Dictionary<string, string>? Parse(string target)
    {
        var parts = target.Split('?', 2);
        if (parts[0] != "/") return null;
        var parameters = new Dictionary<string, string>();
        if (parts.Length < 2) return parameters;
        foreach (var pair in parts[1].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var nameAndValue = pair.Split('=', 2);
            parameters[Decode(nameAndValue[0])] = nameAndValue.Length > 1 ? Decode(nameAndValue[1]) : "";
        }
        return parameters;
    }

    private static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

    private static string Page(string message) => $$"""
        <!DOCTYPE html>
        <html><head><meta charset="utf-8"><title>Cadence</title>
        <style>body { font: 16px system-ui, sans-serif; margin: 15vh auto; max-width: 30em; text-align: center; }</style>
        </head><body><p>{{message}}</p></body></html>
        """;

    public void Dispose() => _listener.Stop();
}
