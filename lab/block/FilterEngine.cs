using System.Buffers.Binary;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using static OnionHop.Lab.Block.Native;

namespace OnionHop.Lab.Block;

public enum BlockState { Off, On, Damaged }

public sealed record BlockReport(BlockState State, BlockRequest? Request, int Found, int Expected, IReadOnlyList<string> Differences);

/// <summary>
/// One connection to the Windows filter engine. The session is not dynamic and nothing is marked persistent, so the
/// filters are "static": they stay when this program ends or is killed, and they are gone after a restart of Windows.
/// </summary>
public sealed unsafe class FilterEngine : IDisposable
{
    private static readonly Guid ProviderKey = new("9f88b3f9-2025-4172-aee0-77e004b603fb");
    private static readonly Guid SubLayerKey = new("d1cb59f1-caac-4b22-a3a3-ecca980f43f1");
    private const string Name = "OnionHop traffic block";
    private const string Description = "Lets nothing out but the OnionHop tunnel. OnionHop removes it; a restart of Windows does too.";

    private nint _engine;

    public FilterEngine()
    {
        using var memory = new Arena();
        var session = memory.New<Session>();
        session->Display = new DisplayData { Name = memory.Text(Name), Description = memory.Text(Description) };
        session->TransactionWaitMilliseconds = 10_000;
        nint engine;
        Check(FwpmEngineOpen0(null, AuthnWinNt, null, session, &engine), "open the filter engine");
        _engine = engine;
    }

    /// <summary>Puts the block up or replaces it. One transaction: there is no moment without a block in between.</summary>
    public void TurnOn(BlockRequest request) => InTransaction(() =>
    {
        RemoveEverything();
        AddProviderAndSubLayer(request);
        foreach (var filter in BlockPlan.Build(request))
        {
            using var memory = new Arena();
            ulong id;
            Check(FwpmFilterAdd0(_engine, ToNative(filter, memory), null, &id), $"add the filter '{filter.Name}' ({filter.Layer})");
        }
    });

    /// <summary>Removes whatever carries our provider key, also what an older version or a killed helper left behind.</summary>
    public void TurnOff() => InTransaction(RemoveEverything);

    /// <summary>ONLY FOR THE EXPERIMENT: takes away the block filter of IPv4 connections.</summary>
    public void DeleteForTest(string name, params Layer[] layers)
    {
        var keys = layers.Select(layer => new FilterSpec(name, layer, 0, false).Key).ToHashSet();
        ForEachOwnFilter(filter => { if (keys.Contains(filter->Key)) { Check(FwpmFilterDeleteById0(_engine, filter->Id), "delete a filter"); } });
    }

    /// <summary>Reads everything back from Windows and compares it with what the stored request should have produced.</summary>
    public BlockReport Read()
    {
        var found = new Dictionary<Guid, string>();
        ForEachOwnFilter(filter => found[filter->Key] = Describe(filter));

        var request = ReadRequest(out var providerThere);
        var subLayerThere = SubLayerExists();
        if (!providerThere && !subLayerThere && found.Count == 0)
        {
            return new(BlockState.Off, null, 0, 0, []);
        }

        var differences = new List<string>();
        if (!providerThere) { differences.Add("the provider is missing"); }
        if (!subLayerThere) { differences.Add("the sublayer is missing"); }
        if (request is null)
        {
            differences.Add("the stored request is missing");
            return new(BlockState.Damaged, null, found.Count, 0, differences);
        }

        var plan = BlockPlan.Build(request);
        foreach (var filter in plan)
        {
            using var memory = new Arena();
            if (!found.Remove(filter.Key, out var actual))
            {
                differences.Add($"missing: {filter.Name} ({filter.Layer})");
            }
            else if (actual != Describe(ToNative(filter, memory)))
            {
                differences.Add($"changed: {filter.Name} ({filter.Layer})");
            }
        }

        differences.AddRange(found.Values.Select(text => $"not in the plan: {text}"));
        return new(differences.Count == 0 ? BlockState.On : BlockState.Damaged, request, plan.Count - differences.Count(d => d.StartsWith("missing", StringComparison.Ordinal)),
            plan.Count, differences);
    }

    public static ulong FindAdapter(string alias)
    {
        using var memory = new Arena();
        ulong luid;
        return ConvertInterfaceAliasToLuid(memory.Text(alias), &luid) == 0 ? luid : 0;
    }

    public void Dispose()
    {
        if (_engine != 0)
        {
            _ = FwpmEngineClose0(_engine);
            _engine = 0;
        }
    }

    private void InTransaction(Action work)
    {
        Check(FwpmTransactionBegin0(_engine, 0), "begin a transaction");
        try
        {
            work();
            Check(FwpmTransactionCommit0(_engine), "commit the transaction");
        }
        catch
        {
            _ = FwpmTransactionAbort0(_engine);
            throw;
        }
    }

    private void AddProviderAndSubLayer(BlockRequest request)
    {
        using var memory = new Arena();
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
        // Highest weight: a "hard permit" of another program in a higher sublayer would win against the block.
        subLayer->Weight = ushort.MaxValue;
        Check(FwpmSubLayerAdd0(_engine, subLayer, null), "add the sublayer");
    }

    private void RemoveEverything()
    {
        var ids = new List<ulong>();
        ForEachOwnFilter(filter => ids.Add(filter->Id));
        foreach (var id in ids)
        {
            Check(FwpmFilterDeleteById0(_engine, id), "delete a filter", ErrorFilterNotFound);
        }

        // Pointers to static fields need a copy that does not move.
        var subLayer = SubLayerKey;
        var provider = ProviderKey;
        Check(FwpmSubLayerDeleteByKey0(_engine, &subLayer), "delete the sublayer", ErrorSublayerNotFound);
        Check(FwpmProviderDeleteByKey0(_engine, &provider), "delete the provider", ErrorProviderNotFound);
    }

    private delegate void FilterAction(Filter* filter);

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
                for (var i = 0u; i < count; i++)
                {
                    if ((entries[i]->ProviderKey != null && *entries[i]->ProviderKey == ProviderKey) || entries[i]->SubLayerKey == SubLayerKey)
                    {
                        action(entries[i]);
                    }
                }

                FwpmFreeMemory0((void**)&entries);
                if (count == 0) { return; }
            }
        }
        finally
        {
            _ = FwpmFilterDestroyEnumHandle0(_engine, handle);
        }
    }

    private BlockRequest? ReadRequest(out bool providerThere)
    {
        var key = ProviderKey;
        Provider* provider;
        providerThere = FwpmProviderGetByKey0(_engine, &key, &provider) == 0;
        if (!providerThere) { return null; }
        try
        {
            return JsonSerializer.Deserialize(new ReadOnlySpan<byte>(provider->Data.Data, (int)provider->Data.Size), BlockJson.Default.BlockRequest);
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

    private bool SubLayerExists()
    {
        var key = SubLayerKey;
        SubLayer* subLayer;
        if (FwpmSubLayerGetByKey0(_engine, &key, &subLayer) != 0) { return false; }
        FwpmFreeMemory0((void**)&subLayer);
        return true;
    }

    private static Filter* ToNative(FilterSpec spec, Arena memory)
    {
        var filter = memory.New<Filter>();
        filter->Key = spec.Key;
        filter->Display = new DisplayData { Name = memory.Text($"OnionHop: {spec.Name}"), Description = memory.Text(Description) };
        filter->ProviderKey = memory.Copy(ProviderKey);
        filter->SubLayerKey = SubLayerKey;
        filter->LayerKey = LayerKey(spec.Layer);
        filter->Weight = new Value { Type = TypeUInt8, UInt8 = spec.Weight };
        filter->ActionType = spec.Permit ? ActionPermit : ActionBlock;   // a block cannot be overruled by another sublayer, a permit can
        filter->ConditionCount = (uint)spec.Matches.Length;
        filter->Conditions = spec.Matches.Length == 0 ? null : (Condition*)memory.Bytes(sizeof(Condition) * spec.Matches.Length);
        for (var i = 0; i < spec.Matches.Length; i++)
        {
            filter->Conditions[i] = ToNative(spec.Matches[i], memory);
        }

        return filter;
    }

    private static Condition ToNative(Match match, Arena memory) => match switch
    {
        Match.Loopback => new Condition { Field = ConditionFlags, MatchType = MatchFlagsAllSet, Value = new Value { Type = TypeUInt32, UInt32 = FlagIsLoopback } },
        Match.ProgramPath m => new Condition { Field = ConditionAppId, Value = new Value { Type = TypeByteBlob, Pointer = memory.AppId(m.Path) } },
        Match.LocalInterface m => new Condition { Field = ConditionLocalInterface, Value = new Value { Type = TypeUInt64, Pointer = memory.Copy(m.Luid) } },
        Match.ForwardInterface m => new Condition { Field = ConditionForwardInterface, Value = new Value { Type = TypeUInt64, Pointer = memory.Copy(m.Luid) } },
        Match.Protocol m => new Condition { Field = ConditionProtocol, Value = new Value { Type = TypeUInt8, UInt8 = m.Number } },
        Match.LocalPort m => new Condition { Field = ConditionLocalPort, Value = new Value { Type = TypeUInt16, UInt16 = m.Port } },
        Match.RemotePort m => new Condition { Field = ConditionRemotePort, Value = new Value { Type = TypeUInt16, UInt16 = m.Port } },
        Match.RemoteNetwork m => new Condition { Field = ConditionRemoteAddress, Value = NetworkValue(m.Network, memory) },
        Match.DestinationNetwork m => new Condition { Field = ConditionDestinationAddress, Value = NetworkValue(m.Network, memory) },
        _ => throw new InvalidOperationException(match.GetType().Name),
    };

    private static Value NetworkValue(IPNetwork network, Arena memory)
    {
        var bytes = network.BaseAddress.GetAddressBytes();
        if (bytes.Length == 4)
        {
            var v4 = memory.New<V4AddressAndMask>();
            v4->Address = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            v4->Mask = network.PrefixLength == 0 ? 0 : uint.MaxValue << (32 - network.PrefixLength);
            return new Value { Type = TypeV4AddrMask, Pointer = v4 };
        }

        var v6 = memory.New<V6AddressAndMask>();
        bytes.CopyTo(new Span<byte>(v6->Address, 16));
        v6->PrefixLength = (byte)network.PrefixLength;
        return new Value { Type = TypeV6AddrMask, Pointer = v6 };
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

    /// <summary>Everything that decides about traffic, as text, from the structure that goes to or comes from Windows.</summary>
    private static string Describe(Filter* filter)
    {
        var conditions = new List<string>();
        for (var i = 0u; i < filter->ConditionCount; i++)
        {
            var condition = filter->Conditions[i];
            conditions.Add($"{condition.Field} {condition.MatchType} {DescribeValue(condition.Value)}");
        }

        conditions.Sort(StringComparer.Ordinal);   // Windows may give them back in another order
        // BFE sets the flag "indexed" by itself, so only the flags that change the meaning are compared.
        const uint meaning = 0x1 | 0x2 | 0x8 | 0x20;   // persistent, boot time, clear action right, disabled
        return $"{filter->LayerKey} {filter->SubLayerKey} w{DescribeValue(filter->Weight)} a{filter->ActionType:x} f{filter->Flags & meaning:x} [{string.Join("; ", conditions)}]";
    }

    private static string DescribeValue(Value value) => value.Type switch
    {
        TypeEmpty => "empty",
        TypeUInt8 => $"{value.UInt8}",
        TypeUInt16 => $"{value.UInt16}",
        TypeUInt32 => $"{value.UInt32}",
        TypeUInt64 => $"{*(ulong*)value.Pointer}",
        TypeByteBlob => Convert.ToHexString(new ReadOnlySpan<byte>(((ByteBlob*)value.Pointer)->Data, (int)((ByteBlob*)value.Pointer)->Size)),
        TypeV4AddrMask => $"{((V4AddressAndMask*)value.Pointer)->Address:x8}/{((V4AddressAndMask*)value.Pointer)->Mask:x8}",
        TypeV6AddrMask => $"{Convert.ToHexString(new ReadOnlySpan<byte>(((V6AddressAndMask*)value.Pointer)->Address, 16))}/{((V6AddressAndMask*)value.Pointer)->PrefixLength}",
        _ => $"type {value.Type}",
    };

    private static void Check(uint error, string what, uint alsoFine = 0)
    {
        if (error != 0 && error != alsoFine)
        {
            throw new Win32Exception((int)error, $"Could not {what}: 0x{error:x8} {Marshal.GetPInvokeErrorMessage((int)error)}");
        }
    }

    /// <summary>Unmanaged memory for one call, freed together.</summary>
    private sealed class Arena : IDisposable
    {
        private readonly List<nint> _blocks = [];
        private readonly List<nint> _appIds = [];

        public byte* Bytes(int size)
        {
            var block = NativeMemory.AllocZeroed((nuint)size);
            _blocks.Add((nint)block);
            return (byte*)block;
        }

        public T* New<T>() where T : unmanaged => (T*)Bytes(sizeof(T));

        public T* Copy<T>(T value) where T : unmanaged
        {
            var copy = New<T>();
            *copy = value;
            return copy;
        }

        public char* Text(string text)
        {
            var copy = (char*)Bytes((text.Length + 1) * sizeof(char));
            text.CopyTo(new Span<char>(copy, text.Length));
            return copy;
        }

        public ByteBlob Blob(byte[] data)
        {
            var copy = Bytes(data.Length);
            data.CopyTo(new Span<byte>(copy, data.Length));
            return new ByteBlob { Size = (uint)data.Length, Data = copy };
        }

        public ByteBlob* AppId(string path)
        {
            ByteBlob* id;
            Check(FwpmGetAppIdFromFileName0(Text(path), &id), $"find the program {path}");
            _appIds.Add((nint)id);
            return id;
        }

        public void Dispose()
        {
            foreach (var block in _blocks) { NativeMemory.Free((void*)block); }
            foreach (var id in _appIds)
            {
                var pointer = (void*)id;
                FwpmFreeMemory0(&pointer);
            }
        }
    }
}
