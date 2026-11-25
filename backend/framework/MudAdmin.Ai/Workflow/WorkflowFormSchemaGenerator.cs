using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Workflow;

/// <summary>
/// 表单结构 AI 生成（表单设计器「AI 生成」入口）：
/// 复用对话端口（模型选择/降级/用量统计同一口径），把自然语言描述转成 form-create rule JSON。
/// 只做"文本 → JSON"，不落库、不执行任何生成内容；结构合法性由调用方二次校验。
/// </summary>
public sealed partial class WorkflowFormSchemaGenerator(
    IAiChatClient chatClient,
    IAiModelRegistry modelRegistry,
    IOptions<AiOptions> options,
    ILogger<WorkflowFormSchemaGenerator> logger) : IFormSchemaGenerator
{
    private const int MaxPromptLength = 2000;

    public async Task<FormSchemaGenerationResult> GenerateAsync(FormSchemaGenerationRequest request,
        CancellationToken ct = default)
    {
        var prompt = request.Prompt?.Trim() ?? string.Empty;
        if (prompt.Length == 0)
        {
            return new FormSchemaGenerationResult(false, null, "请先填写表单需求描述", null);
        }
        if (prompt.Length > MaxPromptLength)
        {
            return new FormSchemaGenerationResult(false, null, $"需求描述不能超过 {MaxPromptLength} 字", null);
        }
        if (Encoding.UTF8.GetByteCount(request.ExistingSchema ?? string.Empty)
            > FormSchemaGenerationLimits.MaxExistingSchemaBytes)
        {
            return new FormSchemaGenerationResult(false, null, "已有表单结构超过 256KB 限制", null);
        }
        if (!options.Value.Enabled)
        {
            return new FormSchemaGenerationResult(false, null, "AI 能力未启用，请在系统配置中开启后重试", null);
        }

        var models = await modelRegistry.ListEnabledAsync(ct);
        if (models.Count == 0)
        {
            return new FormSchemaGenerationResult(false, null, "没有可用的 AI 模型，请先在 AI 模型管理中启用一个模型", null);
        }

        try
        {
            var reply = await chatClient.ChatAsync(new AiChatRequest(null,
            [
                new AiChatMessage("system", BuildSystemPrompt(request)),
                new AiChatMessage("user", prompt)
            ], null), ct);

            var content = reply.Content ?? string.Empty;
            if (content.Length > FormSchemaGenerationLimits.MaxReplyCharacters
                || Encoding.UTF8.GetByteCount(content) > FormSchemaGenerationLimits.MaxReplyBytes)
            {
                Log.LogInvalidJson(logger, content.Length);
                return new FormSchemaGenerationResult(false, null,
                    "AI 返回内容超过大小限制，请调整描述后重试", reply.ModelKey);
            }
            var json = ExtractJson(content);
            if (json is null)
            {
                Log.LogInvalidJson(logger, content.Length);
                return new FormSchemaGenerationResult(false, null,
                    "AI 未返回有效的 JSON 结构，请调整描述后重试", reply.ModelKey);
            }
            if (Encoding.UTF8.GetByteCount(json) > FormSchemaGenerationLimits.MaxSchemaBytes)
            {
                return new FormSchemaGenerationResult(false, null,
                    "AI 生成的表单结构超过 1MB 限制，请调整描述后重试", reply.ModelKey);
            }

            return new FormSchemaGenerationResult(true, json, null, reply.ModelKey);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogGenerateFailed(logger, ex);
            // 提供商异常可能包含地址、凭据或内部实现细节，只记录服务端日志，不对页面透传。
            return new FormSchemaGenerationResult(false, null, "AI 生成失败，请稍后重试", null);
        }
    }

    /// <summary>系统提示：把包装契约、控件白名单与输出纪律一次说清（模型只准输出 JSON 对象）</summary>
    private static string BuildSystemPrompt(FormSchemaGenerationRequest request)
    {
        var types = string.Join('、', request.AllowedTypes);
        var builder = new StringBuilder();
        builder.AppendLine("你是 MudAdmin 的在线表单结构生成器。把用户的需求转成 form-create JSON。");
        builder.AppendLine("只输出一个 JSON 对象，不要 Markdown 代码块、不要解释文字。");
        builder.AppendLine("JSON 必须满足以下包装结构：");
        builder.AppendLine("""
            {"schemaVersion":1,"engine":"form-create","engineVersion":"3.3.6","rule":[],"option":{}}
            """);
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"rule 是控件数组，最多 {Math.Clamp(request.MaxNodes, 1, 500)} 个控件；每个控件示例：");
        builder.AppendLine("""
            {"type":"input","field":"title","title":"标题","props":{"placeholder":"请输入标题"},"validate":[{"required":true,"message":"标题不能为空","trigger":"blur"}]}
            """);
        builder.AppendLine(CultureInfo.InvariantCulture, $"type 只允许：{types}。");
        builder.AppendLine("field 必须匹配 ^[A-Za-z_][A-Za-z0-9_]{0,63}$，同一层级不得重复；title 用中文。");
        builder.AppendLine("必填用 validate:[{required:true,message,trigger}]；不要输出函数、脚本、事件或 html 键。");
        builder.AppendLine("select/radio/checkbox 的选项把 [{label,value}] 放在 props.options 中。");
        builder.AppendLine("布局控件（fcRow/col/div/fcTitle/aDivider）可省略 field。");
        if (!string.IsNullOrWhiteSpace(request.ExistingSchema))
        {
            builder.AppendLine("已有表单结构如下，请在它基础上调整而不是从零重写：");
            builder.AppendLine(request.ExistingSchema);
        }
        return builder.ToString();
    }

    /// <summary>从回复中提取第一个完整 JSON 对象（兼容代码块包裹与前后说明文字）</summary>
    private static string? ExtractJson(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var text = CodeFencePattern().Replace(content, string.Empty).Trim();
        var start = text.IndexOf('{');
        if (start < 0)
        {
            return null;
        }

        var depth = 0;
        var inString = false;
        var escaped = false;
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (ch == '\\')
                {
                    escaped = true;
                }
                else if (ch == '"')
                {
                    inString = false;
                }
                continue;
            }

            switch (ch)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;
                    if (depth == 0)
                    {
                        return text[start..(i + 1)];
                    }
                    break;
            }
        }
        return null;
    }

    [GeneratedRegex("```[a-zA-Z]*|```", RegexOptions.Compiled)]
    private static partial Regex CodeFencePattern();

    /// <summary>本类型日志定义</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "表单 AI 生成失败")]
        public static partial void LogGenerateFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "表单 AI 生成未返回 JSON（回复长度 {Length}）")]
        public static partial void LogInvalidJson(ILogger logger, int length);
    }
}
