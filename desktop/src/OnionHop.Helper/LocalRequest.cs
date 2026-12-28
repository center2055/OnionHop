using System.Net;

namespace OnionHop.Helper;

internal static class LocalRequest
{
    /// <summary>To a program on this computer, past every proxy.</summary>
    /// <exception cref="IOException">Nobody listens.</exception>
    public static async Task<HttpStatusCode> SendAsync(HttpRequestMessage request, TimeSpan limit, CancellationToken cancel)
    {
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = limit };
        try
        {
            using var answer = await client.SendAsync(request, cancel).ConfigureAwait(false);
            return answer.StatusCode;
        }
        catch (Exception error) when (error is HttpRequestException || (error is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            throw new IOException($"The tunnel program does not listen: {error.Message}", error);
        }
    }
}
