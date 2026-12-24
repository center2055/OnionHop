namespace OnionHop.Fetch;

/// <summary>Something is wrong with the list, a server or a folder. The message is all that the user gets to see.</summary>
public sealed class FetchException(string message) : Exception(message);
