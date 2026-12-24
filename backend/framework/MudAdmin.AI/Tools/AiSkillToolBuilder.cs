using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 技能工具（<c>skill_{name}</c>）运行期装配的唯一口径：
/// 工具结果只包含「正文 + 资源清单摘要」，并用 <b>带 nonce 的边界标记</b>把不可信内容与模型自身指令隔离。
/// <para>
/// 每次构建注入块生成不可预测的随机 <c>nonce</c>，正文无法预知 nonce，伪造结束标记必然失配；
/// 同时把正文中形如边界的序列中和为中性文本，避免相似文本误导模型（防注入）。
/// </para>
/// </summary>
public static partial class AiSkillToolBuilder
{
    /// <summary>注入内容起始边界前缀（完整形式：<c>&lt;&lt;&lt;技能指令开始:{nonce}&gt;&gt;&gt;</c>）</summary>
    public const string StartMarkerPrefix = "<<<技能指令开始";

    /// <summary>注入内容结束边界前缀（完整形式：<c>&lt;&lt;&lt;技能指令结束:{nonce}&gt;&gt;&gt;</c>）</summary>
    public const string EndMarkerPrefix = "<<<技能指令结束";

    /// <summary>nonce 随机字节数（9 字节 → base64url 12 位，72 bit 足以让伪造不可预测）</summary>
    private const int NonceByteLength = 9;

    /// <summary>工具名硬上限（兼容 OpenAI 兼容端点 <c>^[a-zA-Z0-9_-]{1,64}$</c>）</summary>
    private const int MaxToolNameLength = 64;

    private const string ToolNamePrefix = "skill_";

    /// <summary>正文中任何形如边界（不论 nonce/后缀）的序列都会被中和。</summary>
    private static readonly Regex BoundaryMarkerPattern = GetBoundaryMarkerPattern();

    /// <summary>读取真实结束边界：<c>&lt;&lt;&lt;技能指令结束:{nonce}&gt;&gt;&gt;</c>。</summary>
    private static readonly Regex EndBoundaryPattern = new(
        Regex.Escape(EndMarkerPrefix) + @":[A-Za-z0-9_-]+>>>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UnsafeToolNameChars = GetUnsafeToolNameChars();

    /// <summary>
    /// 构建技能工具名：满足 <c>^[a-zA-Z0-9_-]{1,64}$</c>。
    /// 非白名单字符替换为 <c>_</c>；超 64 时保留前缀 + 截断主体 + 8 位内容哈希，保证不同 name 不碰撞。
    /// </summary>
    public static string ToolName(string skillName)
    {
        ArgumentException.ThrowIfNullOrEmpty(skillName);
        var sanitized = UnsafeToolNameChars.Replace(skillName, "_");
        var candidate = ToolNamePrefix + sanitized;
        if (candidate.Length <= MaxToolNameLength)
        {
            return candidate;
        }

        var hash = ShortHash8(skillName);
        var keep = MaxToolNameLength - ToolNamePrefix.Length - 1 - hash.Length;
        return $"{ToolNamePrefix}{sanitized[..keep]}_{hash}";
    }

    /// <summary>生成本次注入块的随机 nonce（base64url 无填充，12 位）。</summary>
    public static string CreateNonce() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(NonceByteLength))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>构建起始边界：<c>&lt;&lt;&lt;技能指令开始:{nonce}&gt;&gt;&gt;</c></summary>
    public static string BuildStartMarker(string nonce) => $"{StartMarkerPrefix}:{nonce}>>>";

    /// <summary>构建结束边界：<c>&lt;&lt;&lt;技能指令结束:{nonce}&gt;&gt;&gt;</c></summary>
    public static string BuildEndMarker(string nonce) => $"{EndMarkerPrefix}:{nonce}>>>";

    /// <summary>
    /// 读取文本中真实的结束边界（含 nonce 的完整标记），供下游（护栏截断）保留边界复用。
    /// </summary>
    public static bool TryReadBoundaries(string text, out string endMarker)
    {
        endMarker = string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var match = EndBoundaryPattern.Match(text);
        if (!match.Success)
        {
            return false;
        }

        endMarker = match.Value;
        return true;
    }

    /// <summary>
    /// 组装注入给模型的技能内容：元信息、依赖声明行、资源清单（只有路径与摘要，不注入全文）、正文。
    /// 上限是「整个注入块」的预算：元信息 / 依赖行 / 资源清单 / 正文共享，只截正文会让标记与截断说明把总量顶穿。
    /// </summary>
    public static string BuildContent(AiPublishedSkill package, int maxInjectChars,
        IReadOnlyDictionary<string, string>? variables = null)
        => BuildContentWithDiagnostics(package, maxInjectChars, variables).Content;

    /// <summary>
    /// 同 <see cref="BuildContent"/>，额外返回未解析的参数化变量名（不在白名单或取值缺失，占位符原样保留）。
    /// </summary>
    public static (string Content, IReadOnlyList<string> UnresolvedVariables) BuildContentWithDiagnostics(
        AiPublishedSkill package, int maxInjectChars, IReadOnlyDictionary<string, string>? variables = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        var limit = Math.Max(1, maxInjectChars);
        var newline = Environment.NewLine.Length;
        var nonce = CreateNonce();
        var startMarker = BuildStartMarker(nonce);
        var endMarker = BuildEndMarker(nonce);
        var tailLength = endMarker.Length + newline;

        var builder = new StringBuilder();
        builder.AppendLine(startMarker);
        builder.AppendLine(CultureInfo.InvariantCulture, $"技能：{package.Name}（版本 v{package.Version}）");
        if (!string.IsNullOrWhiteSpace(package.Description))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"简介：{package.Description}");
        }

        // 依赖声明行计入注入预算：让模型明确本技能声明的工具与权限
        var metadata = package.Metadata;
        if (metadata is not null)
        {
            if (metadata.BoundTools.Count > 0)
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"依赖工具：{string.Join("、", metadata.BoundTools)}");
            }
            if (metadata.RequiredPermissions.Count > 0)
            {
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"依赖权限：{string.Join("、", metadata.RequiredPermissions)}");
            }
        }

        if (package.Resources.Count > 0)
        {
            builder.AppendLine("附带资源（只读引用，需要时请按路径说明去读取，不要臆造内容）：");
            foreach (var resource in package.Resources)
            {
                var summary = string.IsNullOrWhiteSpace(resource.Summary) ? "无摘要" : resource.Summary;
                builder.AppendLine(CultureInfo.InvariantCulture, $"- {resource.Path}（{resource.Bytes} 字节）{summary}");
            }
        }

        builder.AppendLine("技能正文：");
        // 参数化替换在 nonce 边界之后、预算截断之前；未解析占位符原样保留并由调用方告警
        var (replacedBody, unresolved) = AiSkillParameterInjector.Replace(
            package.Content, metadata?.Variables, variables);
        // 正文是不可信内容：中和其中的伪造边界，防止提前闭合指令块（含替换进来的服务端取值）
        var body = NeutralizeMarkers(replacedBody);
        if (builder.Length + body.Length + tailLength <= limit)
        {
            builder.Append(body);
            builder.AppendLine(endMarker);
            return (builder.ToString(), unresolved);
        }

        // 超预算：正文为共享预算让位；起止标记属防注入隔离边界，任何情况下都不截掉
        var notice = $"（技能内容已按单工具注入上限 {limit} 字符截断，完整内容请查技能资源或联系管理员）";
        var available = limit - builder.Length - notice.Length - tailLength - newline;
        if (available < 1)
        {
            // 预算小到连标记与说明都装不下：仍保留边界与说明，允许轻微超限（单条护栏继续兜底）
            available = 1;
        }

        builder.Append(body.Length <= available ? body : body[..available]);
        builder.AppendLine();
        builder.Append(notice);
        builder.AppendLine(endMarker);
        return (builder.ToString(), unresolved);
    }

    /// <summary>技能工具描述：让模型判断何时加载该技能。</summary>
    public static string BuildDescription(AiPublishedSkill package)
    {
        var summary = Summarize(package.Description);
        return $"按需加载技能「{package.Name}」的完整指令与资源清单"
               + (summary is null ? "；仅在用户任务与该技能领域相关时使用。" : $"：{summary}");
    }

    private static string ShortHash8(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)), 0, 4).ToLowerInvariant();

    /// <summary>把任意不可信文本中形如技能边界的序列替换为中性文本（资源读取复用同一口径）。</summary>
    public static string NeutralizeContent(string body) => NeutralizeMarkers(body);

    /// <summary>把正文中任何形如技能边界的序列替换为不可执行的中性文本。</summary>
    private static string NeutralizeMarkers(string body) =>
        BoundaryMarkerPattern.Replace(body, "[已转义：疑似技能边界标记]");

    private static string? Summarize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var firstLine = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0];
        return firstLine.Length <= 80 ? firstLine : firstLine[..80] + "…";
    }

    [GeneratedRegex("<<<技能指令(?:开始|结束)[^>]*>>>", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetBoundaryMarkerPattern();
    [GeneratedRegex("[^a-zA-Z0-9_-]", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    private static partial Regex GetUnsafeToolNameChars();
}
