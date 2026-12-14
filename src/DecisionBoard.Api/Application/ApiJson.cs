using System.Text.Json;
using System.Text.Json.Serialization;

namespace DecisionBoard.Api.Application;

public static class ApiJson
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}
