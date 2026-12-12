namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 区域语义描述端口（docs/需求说明-06-AI知识库.md §4.1.1，修复 BUG-01）：对给定区域的裁剪图生成一句话/一段话的语义描述。
/// <para>
/// 只服务"纯图形/表格/印章区域没有任何可识别文字"的场景：没有描述时该区域在索引中彻底不存在；
/// 有了描述，索引侧据此建<b>语义占位块</b>（描述进关键词通道，空正文不允许被引用）。
/// </para>
/// <para>
/// 实现放在 <c>MudAdmin.Ai</c>（与 <c>KnowledgeVisionTranscriber</c> 同风格）。此处刻意用
/// <c>modelKey</c> 字符串而非 <see cref="AiModelDescriptor"/>：本程序集禁止反向依赖 <c>MudAdmin.Application</c>
/// （<c>LayeringTests</c> 会红），实现侧按既有模型目录契约解析即可。
/// </para>
/// <para>
/// <b>失败一律返回 null，不抛业务异常</b>：模型未配置 / 不支持视觉 / 上游失败都应由抽取器降级为
/// "保留区域 section + 记诊断"，绝不阻断整篇索引。仅用户取消时抛 <see cref="OperationCanceledException"/>。
/// </para>
/// </summary>
public interface IDocumentRegionDescriber
{
    /// <summary>
    /// 生成区域语义描述。
    /// </summary>
    /// <param name="regionImage">区域裁剪图字节（PNG）</param>
    /// <param name="modelKey">模型键；为空时取全局默认视觉聊天模型</param>
    /// <param name="hint">区域类型提示（如 <c>figure</c>/<c>table</c>/<c>seal</c>），可为 null</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>描述文本；不可用时返回 null</returns>
    Task<string?> DescribeAsync(ReadOnlyMemory<byte> regionImage, string? modelKey,
        string? hint = null, CancellationToken ct = default);
}
