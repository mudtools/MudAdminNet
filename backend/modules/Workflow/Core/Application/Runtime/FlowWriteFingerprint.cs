using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>写请求指纹：JSON 对象键排序、数组保序后求 SHA-256，供任务写与发起回执共用。</summary>
internal static class FlowWriteFingerprint
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public static string Compute(object payload)
    {
        var canonical = Canonicalize(JsonSerializer.SerializeToNode(payload, JsonOptions));
        var bytes = Encoding.UTF8.GetBytes(canonical.ToJsonString(JsonOptions));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static JsonNode Canonicalize(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.Select(property => new KeyValuePair<string, JsonNode?>(
            property.Key, Canonicalize(property.Value))).OrderBy(property => property.Key, StringComparer.Ordinal)),
        JsonArray array => new JsonArray(array.Select(Canonicalize).ToArray()),
        _ => node?.DeepClone()!
    };
}
