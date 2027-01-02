using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Authentication;

namespace WslManager;

/// <summary>It does not work now and will work later without anybody doing something. Waits says for what: "internet" or "server".</summary>
internal sealed class NotNow(string waits, string detail) : Exception(detail)
{
    public string Waits { get; } = waits;
}

/// <summary>
/// The only place that asks a server. It says which program asks, because some publishers refuse a request without a name, and it decides what a failure means:
/// something to wait for, or a <see cref="Problem"/> that waiting never solves.
/// </summary>
internal sealed class Web(HttpClient client)
{
    private static readonly ProductInfoHeaderValue Name = new("WSL-Manager", Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

    /// <param name="from">Go on at this byte. The answer is then PartialContent, or RequestedRangeNotSatisfiable when nothing is left. A server that cannot go on sends everything.</param>
    public async Task<HttpResponseMessage> Ask(string address, CancellationToken stop, long from = 0, string kind = "", bool isPacked = false)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, address);
        ask.Headers.UserAgent.Add(Name);
        if (kind.Length > 0) ask.Headers.Accept.ParseAdd(kind);
        if (isPacked) ask.Headers.AcceptEncoding.ParseAdd("gzip");
        if (from > 0) ask.Headers.Range = new RangeHeaderValue(from, null);
        HttpResponseMessage answer;
        try { answer = await client.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false); }
        catch (HttpRequestException error) { throw Meaning(error, address); }
        catch (OperationCanceledException error) when (!stop.IsCancellationRequested) { throw new NotNow("internet", error.Message); }
        if (answer.IsSuccessStatusCode || from > 0 && answer.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) return answer;
        using (answer) throw Meaning(answer.StatusCode, address, "publisher");
    }

    /// <summary>Read the next part. A connection that breaks or says nothing for half a minute is gone.</summary>
    public static async Task<int> Read(Stream from, Memory<byte> buffer, CancellationToken stop)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop);
        quiet.CancelAfter(TimeSpan.FromSeconds(30));
        try { return await from.ReadAsync(buffer, quiet.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new NotNow("internet", "No answer for 30 seconds"); }
        catch (Exception error) when (error is IOException or HttpRequestException) { throw new NotNow("internet", error.Message); }
    }

    private static Exception Meaning(HttpRequestException error, string address)
    {
        // A wrong certificate stays wrong: the clock of the PC, or something that reads the connection. A connection that broke while it was made has no such reason.
        for (Exception? inner = error; inner is not null; inner = inner.InnerException)
            if (inner is AuthenticationException) return new Problem(Problem.NotSecure, error.Message, ("address", address));
        return error.StatusCode is { } status ? Meaning(status, address, "proxy") : new NotNow("internet", error.Message);
    }

    /// <summary>The server is there and has answered. Only when it is busy is it worth waiting.</summary>
    private static Exception Meaning(HttpStatusCode status, string address, string by) =>
        (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            ? new NotNow("server", $"{(int)status} {address}")
            : new Problem(Problem.ServerRefused, $"{(int)status} {status}", ("address", address), ("status", ((int)status).ToString()), ("by", by));
}
