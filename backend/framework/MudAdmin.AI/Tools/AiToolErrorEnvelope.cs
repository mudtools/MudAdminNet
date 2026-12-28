using System.Text.Encodings.Web;
using System.Text.Json;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 工具结果与错误信封：统一宽松转义的序列化口径、标准错误 JSON 结构与预检问题收敛，
/// 中间件护栏与调度/工作流等工具服务共用同一处实现，避免各写一份。
/// </summary>
internal static class AiToolErrorEnvelope
{
    /// <summary>工具结果 JSON 序列化选项（宽松转义），错误与截断信封共用。</summary>
    public static readonly JsonSerializerOptions SerializerOptions =
        JsonDefaults.CreateWeb(options => options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

    /// <summary>标准错误信封：模型据此换工具或收口；业务错误码对子智能体链路原样透传。</summary>
    public static string Error(string code, string message)
        => JsonSerializer.Serialize(new { error = code, message }, SerializerOptions);

    /// <summary>按同一序列化档输出工具结果对象（调用点不直接触碰 JsonSerializer）。</summary>
    public static string Serialize(object? value) => JsonSerializer.Serialize(value, SerializerOptions);

    /// <summary>按同一序列化档解析工具入参对象。</summary>
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, SerializerOptions);

    /// <summary>异常消息摘要：异常未带消息时回落到服务侧兜底文案。</summary>
    public static string Message(Exception ex, string fallback)
        => string.IsNullOrWhiteSpace(ex.Message) ? fallback : ex.Message;

    /// <summary>
    /// 多个预检问题按影响优先级收敛为一个工具层错误码：先命中优先级表内首个码，
    /// 否则取问题列表首项，空列表回落到兜底码。
    /// </summary>
    public static string PickIssueCode<T>(IReadOnlyList<T> issues, Func<T, string> codeOf,
        IReadOnlyList<string>? priorityCodes, string fallback)
    {
        if (priorityCodes is not null)
        {
            foreach (var code in priorityCodes)
            {
                if (issues.Any(item => codeOf(item) == code))
                {
                    return code;
                }
            }
        }

        return issues.Count > 0 ? codeOf(issues[0]) : fallback;
    }

    /// <summary>预检问题描述拼接：顺序即门面给出的优先级，分隔符统一为中文分号。</summary>
    public static string DescribeIssues<T>(IReadOnlyList<T> issues, Func<T, string> messageOf)
        => string.Join("；", issues.Select(messageOf));

    /// <summary>从结果对象提取文本长度（兼容框架把字符串规范化成 JsonElement）。</summary>
    public static string? AsString(object? result)
        => result switch
        {
            string text => text,
            JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString(),
            _ => null
        };

    /// <summary>结果文本长度：用于单条结果预算登记。</summary>
    public static int CharsOf(object? result) => AsString(result)?.Length ?? 0;
}
