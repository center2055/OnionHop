using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Net;

/// <summary>What is asked. The way is not in here, because it is not up to the question.</summary>
/// <param name="Address">With https.</param>
internal sealed record WebQuestion(Uri Address)
{
    /// <summary>Sent with POST. Null: it is only a GET.</summary>
    public WebBody? Body { get; init; }

    public int MostBytes { get; init; } = 256 * 1024;

    /// <summary>For everything together, from the connection to the last byte.</summary>
    public TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Whether the site may send us on to another one.</summary>
    public bool MayGoElsewhere { get; init; }
}

internal sealed record WebBody(string Type, string Text);

/// <param name="Text">Read as UTF-8.</param>
/// <param name="AsOf">When the server wrote it, by its own clock. Null: it did not say.</param>
internal sealed record WebAnswer(string Text, DateTimeOffset? AsOf);

/// <summary>There is no usable answer. The message names no site, no address and no person, so it can stand in the log.</summary>
internal sealed class WebFailure(string message) : Exception(message)
{
    /// <summary>The certificate is that of the site and good, but not today. Most likely the clock of this computer is wrong.</summary>
    public bool IsDateWrong { get; init; }
}

/// <summary>
/// The one web client of OnionHop. It only takes a request together with its way, and never uses the proxy of the system.
/// </summary>
/// <param name="time">For the time limits.</param>
/// <param name="certificates">Only tests have others than the usual ones.</param>
internal sealed class RouteClient(TimeProvider time, Certificates? certificates = null)
{
    private readonly Certificates _certificates = certificates ?? Certificates.Usual;

    private const int MostRedirects = 5;

    /// <exception cref="WebFailure">There is no usable answer, also when it took too long.</exception>
    /// <exception cref="ReasonException">The bridge program on the way has ended (#74).</exception>
    /// <exception cref="OperationCanceledException">Only when the caller cancels (#65).</exception>
    public async Task<WebAnswer> AskAsync(WebWay way, WebQuestion question, CancellationToken cancel)
    {
        using var limit = new CancellationTokenSource(question.Limit, time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, limit.Token);
        var isDateWrong = false;
        using var client = new HttpMessageInvoker(HandlerFor(way, () => isDateWrong = true));
        try
        {
            return await AskAsync(client, question, over.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException or IOException or SocketException)
        {
            cancel.ThrowIfCancellationRequested();
            if (error.GetBaseException() is ReasonException here) throw here;
            throw new WebFailure(limit.IsCancellationRequested ? "It took too long" : Why(error)) { IsDateWrong = isDateWrong };
        }
    }

    /// <summary>A new one for every request, so that two purposes never share a connection.</summary>
    internal SocketsHttpHandler HandlerFor(WebWay way, Action onWrongDate) => new()
    {
        // Without this .NET takes the proxy of the system or of the environment.
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        ConnectCallback = async (request, cancel) => await way.OpenAsync(new Destination(request.DnsEndPoint.Host, request.DnsEndPoint.Port), cancel).ConfigureAwait(false),

        // Else a visit through Tor would show the website a ticket from an earlier one without Tor.
        SslOptions = new SslClientAuthenticationOptions
        {
            AllowTlsResume = false,
            CertificateChainPolicy = _certificates.Policy,
            RemoteCertificateValidationCallback = (_, _, chain, errors) =>
            {
                if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)) return false;
                if (_certificates.IsOnlyDateWrong(chain)) onWrongDate();
                return _certificates.IsGood(chain, errors);
            },
        },
    };

    private static async Task<WebAnswer> AskAsync(HttpMessageInvoker client, WebQuestion question, CancellationToken cancel)
    {
        var address = question.Address;
        for (var redirects = 0; redirects <= MostRedirects; redirects++)
        {
            if (address.Scheme != Uri.UriSchemeHttps) throw new WebFailure("The address is not protected by https");
            using var request = RequestFor(address, question.Body);
            using var answer = await client.SendAsync(request, cancel).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.OK) return new WebAnswer(await ReadAsync(answer.Content, question.MostBytes, cancel).ConfigureAwait(false), AsOf(answer.Headers));

            // What was sent must not go to an address that nobody has asked for.
            if (question.Body is not null || (int)answer.StatusCode is < 300 or > 399 || !Uri.TryCreate(address, answer.Headers.Location, out var next)) throw new WebFailure($"The answer has the status {(int)answer.StatusCode}");
            if (next.Authority != address.Authority && !question.MayGoElsewhere) throw new WebFailure("The site sends us to another one");
            address = next;
        }

        throw new WebFailure("The site sends us in circles");
    }

    private static HttpRequestMessage RequestFor(Uri address, WebBody? body)
    {
        var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, address);
        request.Headers.UserAgent.ParseAdd(Contracts.ProductName);
        if (body is null) return request;

        // As bytes, because a text would get "charset" behind its type, which Tor's bridge service refuses.
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body.Text)) { Headers = { ContentType = new MediaTypeHeaderValue(body.Type) } };
        return request;
    }

    private static async Task<string> ReadAsync(HttpContent content, int mostBytes, CancellationToken cancel)
    {
        var stream = await content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        var bytes = new byte[mostBytes + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancel).ConfigureAwait(false);
        return count <= mostBytes ? Encoding.UTF8.GetString(bytes, 0, count) : throw new WebFailure("The answer is too long");
    }

    /// <summary>A cache on the way keeps the old date and says how long ago that was.</summary>
    private static DateTimeOffset? AsOf(HttpResponseHeaders headers) => headers.Date + (headers.Age ?? TimeSpan.Zero);

    private static string Why(Exception error) => error.GetBaseException() is AuthenticationException ? "The certificate of the site is wrong" : "There is no connection to the site";
}
