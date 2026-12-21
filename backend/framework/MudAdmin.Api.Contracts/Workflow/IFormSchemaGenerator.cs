namespace MudAdmin.Api.Contracts.Workflow;

/// <summary>表单 AI 生成共用的输入体积上限</summary>
public static class FormSchemaGenerationLimits
{
    /// <summary>作为增量调整基线的已有 schema 最大 UTF-8 字节数</summary>
    public const int MaxExistingSchemaBytes = 256 * 1024;

    /// <summary>模型回复最大字符数，防止无界文本进入 JSON 扫描</summary>
    public const int MaxReplyCharacters = 1024 * 1024;

    /// <summary>模型回复最大 UTF-8 字节数</summary>
    public const int MaxReplyBytes = 2 * 1024 * 1024;

    /// <summary>生成 schema 最大 UTF-8 字节数，与运行时表单结构上限一致</summary>
    public const int MaxSchemaBytes = 1024 * 1024;
}

/// <summary>
/// 表单结构 AI 生成请求：<paramref name="Prompt"/> 为业务描述初稿，
/// <paramref name="AllowedTypes"/> 为设计器白名单控件类型（生成结果必须落在白名单内），
/// <paramref name="ExistingSchema"/> 非空表示在已有结构上增量调整。
/// </summary>
public sealed record FormSchemaGenerationRequest(
    string Prompt,
    IReadOnlyList<string> AllowedTypes,
    int MaxNodes = 80,
    string? ExistingSchema = null);

/// <summary>
/// 表单结构 AI 生成结果：<paramref name="Schema"/> 为 form-create rule JSON 文本；
/// 失败时 <paramref name="Message"/> 给出可读原因，不抛异常（页面直接展示）。
/// 生成的 JSON 仍需调用方按 <c>WorkflowFormRuleValidator</c> 二次校验。
/// </summary>
public sealed record FormSchemaGenerationResult(bool Success, string? Schema, string? Message, string? ModelKey);

/// <summary>
/// 表单结构生成端口：实现放在 AI 适配器（<c>MudAdmin.AI</c>），
/// 模块只依赖本端口；非 Web 宿主未加载 AI 时由基础设施层注册空实现。
/// </summary>
public interface IFormSchemaGenerator
{
    /// <summary>按自然语言描述生成表单 rule JSON</summary>
    Task<FormSchemaGenerationResult> GenerateAsync(FormSchemaGenerationRequest request,
        CancellationToken ct = default);
}
