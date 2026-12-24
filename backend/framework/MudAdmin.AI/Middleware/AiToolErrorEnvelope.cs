using System.Text.Encodings.Web;
using System.Text.Json;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 工具错误/截断信封：与旧护栏完全一致的 JSON 结构与序列化选项（宽松转义），
/// 模型据此换工具或收口；错误码对子智能体链路业务码原样透传。
/// </summary>
internal static class AiToolErrorEnvelope
{
    /// <summary>工具结果 JSON 序列化选项（宽松转义），错误与截断信封共用。</summary>
    public static readonly JsonSerializerOptions SerializerOptions =
        JsonDefaults.CreateWeb(options => options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

    public static string Error(string code, string message)
        => JsonSerializer.Serialize(new { error = code, message }, SerializerOptions);

    /// <summary>按同一序列化档输出工具结果对象（调用点不直接触碰 JsonSerializer）。</summary>
    public static string Serialize(object? value) => JsonSerializer.Serialize(value, SerializerOptions);

    /// <summary>从结果对象提取文本长度（兼容框架把字符串规范化成 JsonElement）。</summary>
    public static string? AsString(object? result)
        => result switch
        {
            string text => text,
            JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString(),
            _ => null
        };

    public static int CharsOf(object? result) => AsString(result)?.Length ?? 0;
}
