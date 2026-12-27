using System.Text.Json;
using System.Text.Json.Serialization;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Bridges.Supply;

/// <summary>Everything that this folder reads and writes as JSON.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    WriteIndented = true, NewLine = "\n", DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Converters = [typeof(TransportAsName)])]
[JsonSerializable(typeof(ExitCountriesFile))]
[JsonSerializable(typeof(SavedLists))]
[JsonSerializable(typeof(ServiceQuestion))]
[JsonSerializable(typeof(ServiceAnswer))]
[JsonSerializable(typeof(Dictionary<string, string[]?>))]
internal sealed partial class SupplyJson : JsonSerializerContext;
