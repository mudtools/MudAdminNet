namespace MudAdmin.Api.Contracts.Numbering;

/// <summary>
/// 单据编号取号端口（模块只依赖本契约，不感知规则表/FreeSql）。
/// 取号只在服务端写命令内调用；预览只读、不消耗。
/// </summary>
public interface IBillCodeGenerator
{
    /// <summary>取号并消耗流水（无流水段的模板不写计数器）</summary>
    Task<BillCodeResult> NextAsync(BillCodeRequest request, CancellationToken ct = default);

    /// <summary>试算，不消耗；缺失变量以 [变量名] 占位并回传 MissingVariables</summary>
    Task<BillCodePreview> PreviewAsync(string ruleCode,
        IReadOnlyDictionary<string, string?>? variables = null, CancellationToken ct = default);

    /// <summary>表单发布等入口的前置校验：不存在/停用/模板非法即抛业务异常</summary>
    Task EnsureUsableAsync(string ruleCode, CancellationToken ct = default);
}

/// <summary>取号请求（变量只取表单顶层标量）</summary>
public sealed record BillCodeRequest(string RuleCode,
    IReadOnlyDictionary<string, string?>? Variables = null);

/// <summary>取号结果</summary>
public sealed record BillCodeResult(string Code, string RuleCode, string Period,
    long Serial, DateTimeOffset IssuedAtUtc);

/// <summary>试算结果</summary>
public sealed record BillCodePreview(string Code, string RuleCode, string Period,
    long? Serial, IReadOnlyList<string> MissingVariables);
