namespace OnionHop.Helper.Linux;

/// <summary>
/// The rules of OnionHop in one of the two firewalls that Linux has. Both put them into places of our own and leave those of
/// others alone. A call that fails throws an <see cref="IOException"/>.
/// </summary>
internal interface IFirewall
{
    string Name { get; }

    /// <summary>False: its program is not installed, or this computer does not let it do anything.</summary>
    bool Works();

    /// <summary>Puts the block up or replaces it. There is no moment without one in between.</summary>
    void PutBlock(bool allowLocalNetwork);

    /// <summary>What stands of the block now. Null: nothing.</summary>
    BlockListing? ReadBlock();

    /// <summary>Also when there is none.</summary>
    void RemoveBlock();

    /// <summary>The rules that go with a tunnel. They replace those that are there.</summary>
    /// <param name="onlySomeApps">Then programs that are tied to an address of this computer are led back into the tunnel.</param>
    /// <returns>False: it cannot lead them back, but the rest stands.</returns>
    bool PutTunnelRules(bool onlySomeApps);

    /// <summary>False: another program has emptied the firewall.</summary>
    bool HasTunnelRules(bool onlySomeApps);

    /// <summary>Also when there are none.</summary>
    void RemoveTunnelRules();

    /// <summary>Calls it as soon as somebody else changes the block. Null: this firewall does not tell.</summary>
    IDisposable? Watch(Action touched);
}

/// <param name="Text">As the firewall lists it. The same rules always give the same text.</param>
/// <param name="Problems">What is missing, in English and only for the log.</param>
internal sealed record BlockListing(string Text, IReadOnlyList<string> Problems);
