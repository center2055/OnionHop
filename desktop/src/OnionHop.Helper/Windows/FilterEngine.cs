using System.Buffers.Binary;
using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using OnionHop.Tunnel;
using static OnionHop.Helper.Windows.FilterNative;

namespace OnionHop.Helper.Windows;

/// <summary>
/// One connection to the filters of Windows. The session is not a dynamic one and nothing is marked as persistent: so the
/// filters stay when this program ends in whatever way, and Windows forgets them when it is restarted.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class FilterEngine : IDisposable
{
    private const string Name = "OnionHop block";
    private const string Description = "Lets nothing out past the tunnel of OnionHop. OnionHop takes it away again.";

    /// <summary>
    /// Everything of ours carries these two. They are the same in all versions, so each of them finds the block of the others.
    /// </summary>
    private static readonly Guid ProviderKey = new("9f88b3f9-2025-4172-aee0-77e004b603fb");

    private static readonly Guid SubLayerKey = new("d1cb59f1-caac-4b22-a3a3-ecca980f43f1");

    private nint _engine;

    public FilterEngine()
    {
        using var memory = new NativeRoom();
        var session = memory.New<Session>();
        session->Display = new DisplayData { Name = memory.Text(Name), Description = memory.Text(Description) };
        session->TransactionWaitMilliseconds = 10_000;
        nint engine;
        Check(FwpmEngineOpen0(null, AuthnWinNt, null, session, &engine), "open the filters");
        _engine = engine;
    }

    /// <summary>One transaction, so there is no moment without a block when one stands already.</summary>
    public void Set(BlockRequest request) => InTransaction(() =>
    {
        RemoveEverything();
        AddProviderAndSubLayer(request);
        foreach (var filter in BlockPlan.Build(request))
        {
            using var memory = new NativeRoom();
            ulong id;
            Check(FwpmFilterAdd0(_engine, ToNative(filter, memory), null, &id), $"add the filter '{filter.Name}' ({filter.Layer})");
        }
    });

    public void Remove() => InTransaction(RemoveEverything);

    /// <summary>Reads everything back and compares it with what the request that is stored beside it should have made.</summary>
    public BlockReport Read()
    {
        var found = new Dictionary<Guid, string>();
        ForEachOwnFilter(filter => found[filter->Key] = Describe(filter));
        var request = ReadRequest(out var hasProvider);
        var hasSubLayer = HasSubLayer();
        if (!hasProvider && !hasSubLayer && found.Count == 0) return BlockReport.None;

        var problems = new List<string>();
        if (!hasSubLayer) problems.Add("The sublayer is missing.");
        if (request is null)
        {
            problems.Add("Nobody can read what was asked for.");
            return new(BlockState.Damaged, null, problems);
        }

        foreach (var filter in BlockPlan.Build(request))
        {
            using var memory = new NativeRoom();
            if (!found.Remove(filter.Key, out var actual)) problems.Add($"The filter '{filter.Name}' ({filter.Layer}) is missing.");
            else if (actual != Describe(ToNative(filter, memory))) problems.Add($"The filter '{filter.Name}' ({filter.Layer}) was changed.");
        }

        problems.AddRange(found.Values.Select(text => $"A filter does not belong there: {text}"));
        return new(problems.Count == 0 ? BlockState.On : BlockState.Damaged, request, problems);
    }

    public void Dispose()
    {
        if (_engine == 0) return;
        _ = FwpmEngineClose0(_engine);
        _engine = 0;
    }

    private void InTransaction(Action work)
    {
        Check(FwpmTransactionBegin0(_engine, 0), "begin a change");
        try
        {
            work();
            Check(FwpmTransactionCommit0(_engine), "finish a change");
        }
        catch
        {
            _ = FwpmTransactionAbort0(_engine);
            throw;
        }
    }

    private void AddProviderAndSubLayer(BlockRequest request)
    {
        using var memory = new NativeRoom();
        var display = new DisplayData { Name = memory.Text(Name), Description = memory.Text(Description) };

        var provider = memory.New<Provider>();
        provider->Key = ProviderKey;
        provider->Display = display;
        provider->Data = memory.Blob(JsonSerializer.SerializeToUtf8Bytes(request, BlockJson.Default.BlockRequest));
        Check(FwpmProviderAdd0(_engine, provider, null), "add the provider");

        var subLayer = memory.New<SubLayer>();
        subLayer->Key = SubLayerKey;
        subLayer->Display = display;
        subLayer->ProviderKey = memory.Copy(ProviderKey);

        // The highest there is: a program with a hard "yes" in a higher sublayer would win against the block.
        subLayer->Weight = ushort.MaxValue;
        Check(FwpmSubLayerAdd0(_engine, subLayer, null), "add the sublayer");
    }

    private void RemoveEverything()
    {
        var ids = new List<ulong>();
        ForEachOwnFilter(filter => ids.Add(filter->Id));
        foreach (var id in ids) Check(FwpmFilterDeleteById0(_engine, id), "remove a filter", ErrorFilterNotFound);

        var subLayer = SubLayerKey;
        var provider = ProviderKey;
        Check(FwpmSubLayerDeleteByKey0(_engine, &subLayer), "remove the sublayer", ErrorSublayerNotFound);
        Check(FwpmProviderDeleteByKey0(_engine, &provider), "remove the provider", ErrorProviderNotFound);
    }

    private delegate void FilterAction(Filter* filter);

    /// <summary>Whatever carries one of our keys, also when somebody has changed the other one.</summary>
    private void ForEachOwnFilter(FilterAction action)
    {
        nint handle;
        Check(FwpmFilterCreateEnumHandle0(_engine, null, &handle), "list the filters");
        try
        {
            while (true)
            {
                Filter** entries;
                uint count;
                Check(FwpmFilterEnum0(_engine, handle, 256, &entries, &count), "read the filters");
                try
                {
                    for (var i = 0u; i < count; i++)
                    {
                        if ((entries[i]->ProviderKey != null && *entries[i]->ProviderKey == ProviderKey) || entries[i]->SubLayerKey == SubLayerKey) action(entries[i]);
                    }
                }
                finally
                {
                    FwpmFreeMemory0((void**)&entries);
                }

                if (count == 0) return;
            }
        }
        finally
        {
            _ = FwpmFilterDestroyEnumHandle0(_engine, handle);
        }
    }

    private BlockRequest? ReadRequest(out bool hasProvider)
    {
        var key = ProviderKey;
        Provider* provider;
        hasProvider = Exists(FwpmProviderGetByKey0(_engine, &key, &provider), "read the provider", ErrorProviderNotFound);
        if (!hasProvider) return null;
        try
        {
            var request = JsonSerializer.Deserialize(new ReadOnlySpan<byte>(provider->Data.Data, (int)provider->Data.Size), BlockJson.Default.BlockRequest);

            // .NET leaves out what is missing in the text without a word.
            return request is { TunnelProgram: not null, Only: null or { Programs: not null, NameService: not null } } ? request : null;
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            FwpmFreeMemory0((void**)&provider);
        }
    }

    private bool HasSubLayer()
    {
        var key = SubLayerKey;
        SubLayer* subLayer;
        if (!Exists(FwpmSubLayerGetByKey0(_engine, &key, &subLayer), "read the sublayer", ErrorSublayerNotFound)) return false;
        FwpmFreeMemory0((void**)&subLayer);
        return true;
    }

    private static Filter* ToNative(FilterSpec spec, NativeRoom memory)
    {
        var filter = memory.New<Filter>();
        filter->Key = spec.Key;
        filter->Display = new DisplayData { Name = memory.Text($"OnionHop: {spec.Name}"), Description = memory.Text(Description) };
        filter->ProviderKey = memory.Copy(ProviderKey);
        filter->SubLayerKey = SubLayerKey;
        filter->LayerKey = LayerKey(spec.Layer);
        filter->Weight = new Value { Type = TypeUInt8, UInt8 = spec.Weight };

        // Our "no" is final for Windows, our "yes" is not: what another program blocks stays blocked.
        filter->ActionType = spec.Permit ? ActionPermit : ActionBlock;
        filter->ConditionCount = (uint)spec.Matches.Length;
        filter->Conditions = spec.Matches.Length == 0 ? null : (Condition*)memory.Bytes(sizeof(Condition) * spec.Matches.Length);
        for (var i = 0; i < spec.Matches.Length; i++) filter->Conditions[i] = ToNative(spec.Matches[i], memory);
        return filter;
    }

    private static Condition ToNative(Match match, NativeRoom memory) => match switch
    {
        Match.Loopback => new() { Field = ConditionFlags, MatchType = MatchFlagsAllSet, Value = new() { Type = TypeUInt32, UInt32 = FlagIsLoopback } },
        Match.Program program => new() { Field = ConditionAppId, Value = new() { Type = TypeByteBlob, Pointer = memory.Copy(memory.Blob(ProgramName.ToBytes(program.Name))) } },
        Match.LocalAdapter adapter => new() { Field = ConditionLocalInterface, Value = new() { Type = TypeUInt64, Pointer = memory.Copy(adapter.Number) } },
        Match.ForwardAdapter adapter => new() { Field = ConditionForwardInterface, Value = new() { Type = TypeUInt64, Pointer = memory.Copy(adapter.Number) } },
        Match.Protocol protocol => new() { Field = ConditionProtocol, Value = new() { Type = TypeUInt8, UInt8 = protocol.Number } },
        Match.LocalPort local => new() { Field = ConditionLocalPort, Value = new() { Type = TypeUInt16, UInt16 = local.Port } },
        Match.RemotePort remote => new() { Field = ConditionRemotePort, Value = new() { Type = TypeUInt16, UInt16 = remote.Port } },
        Match.RemoteNetwork remote => new() { Field = ConditionRemoteAddress, Value = NetworkValue(remote.Network, memory) },
        Match.Destination destination => new() { Field = ConditionDestinationAddress, Value = NetworkValue(destination.Network, memory) },
        _ => throw new ArgumentOutOfRangeException(nameof(match)),
    };

    private static Value NetworkValue(IPNetwork network, NativeRoom memory)
    {
        var bytes = network.BaseAddress.GetAddressBytes();
        if (bytes.Length == 4)
        {
            var v4 = memory.New<V4AddressAndMask>();
            v4->Address = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            v4->Mask = uint.MaxValue << (32 - network.PrefixLength);
            return new() { Type = TypeV4AddrMask, Pointer = v4 };
        }

        var v6 = memory.New<V6AddressAndMask>();
        bytes.CopyTo(new Span<byte>(v6->Address, 16));
        v6->PrefixLength = (byte)network.PrefixLength;
        return new() { Type = TypeV6AddrMask, Pointer = v6 };
    }

    private static Guid LayerKey(Layer layer) => layer switch
    {
        Layer.ConnectV4 => LayerAleAuthConnectV4,
        Layer.ConnectV6 => LayerAleAuthConnectV6,
        Layer.AcceptV4 => LayerAleAuthRecvAcceptV4,
        Layer.AcceptV6 => LayerAleAuthRecvAcceptV6,
        Layer.ForwardV4 => LayerIpForwardV4,
        Layer.ForwardV6 => LayerIpForwardV6,
        _ => throw new ArgumentOutOfRangeException(nameof(layer)),
    };

    /// <summary>Everything in a filter that decides about traffic, as text. Used for those of Windows and for those of the plan.</summary>
    private static string Describe(Filter* filter)
    {
        var conditions = new List<string>();
        for (var i = 0u; i < filter->ConditionCount; i++)
        {
            var condition = filter->Conditions[i];
            conditions.Add($"{condition.Field} {condition.MatchType} {Describe(condition.Value)}");
        }

        // Windows can give them back in another order, and it sets a flag of its own ("indexed") that means nothing for us.
        conditions.Sort(StringComparer.Ordinal);
        return $"{filter->LayerKey} {filter->SubLayerKey} {Describe(filter->Weight)} {filter->ActionType:x} {filter->Flags & FlagsWithMeaning:x} [{string.Join("; ", conditions)}]";
    }

    private static string Describe(Value value) => value.Type switch
    {
        TypeEmpty => "empty",
        TypeUInt8 => $"{value.UInt8}",
        TypeUInt16 => $"{value.UInt16}",
        TypeUInt32 => $"{value.UInt32}",
        TypeUInt64 => $"{*(ulong*)value.Pointer}",
        TypeByteBlob => ProgramName.FromBytes(new((((ByteBlob*)value.Pointer)->Data), (int)((ByteBlob*)value.Pointer)->Size)),
        TypeV4AddrMask => $"{((V4AddressAndMask*)value.Pointer)->Address:x8}/{((V4AddressAndMask*)value.Pointer)->Mask:x8}",
        TypeV6AddrMask => $"{Convert.ToHexString(new ReadOnlySpan<byte>(((V6AddressAndMask*)value.Pointer)->Address, 16))}/{((V6AddressAndMask*)value.Pointer)->PrefixLength}",
        _ => $"type {value.Type}",
    };

    private static bool Exists(uint error, string what, uint notFound)
    {
        Check(error, what, notFound);
        return error == 0;
    }

    private static void Check(uint error, string what, uint alsoFine = 0)
    {
        if (error != 0 && error != alsoFine) throw WindowsError.Of(error, what);
    }
}
