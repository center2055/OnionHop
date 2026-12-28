using OnionHop.Core.Connecting;

namespace OnionHop.Platform;

/// <summary>Asks the user for administrator rights and starts the helper, one for each system.</summary>
internal interface IHelperStarter
{
    /// <summary>
    /// The stream leads to whoever has connected. Only the code in its first answer proves that this is the helper.
    /// </summary>
    /// <param name="code">For the start line. New each time.</param>
    /// <param name="cancel">OnionHop ends. The question stays on the screen, but a helper that is allowed after this finds nobody and ends.</param>
    /// <exception cref="ReasonException">The user said no, or no helper came.</exception>
    Task<Stream> StartAsync(string code, CancellationToken cancel);

    /// <summary>Whether a helper that was ended by force has left something behind. Needs no rights, because nothing is changed.</summary>
    bool HasLeftovers();
}
