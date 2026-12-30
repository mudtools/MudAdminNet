namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 出站策略模式（唯一的三态语义，禁止再用"空数组"表达"禁止出站"）：
/// <list type="bullet">
/// <item><see cref="Disabled"/>：禁止出站，调用方立即失败；</item>
/// <item><see cref="PublicOnly"/>：只做公网地址校验（防 SSRF），任意公网主机放行；</item>
/// <item><see cref="AllowList"/>：必须登记 <see cref="OutboundTargetOptions.AllowedHosts"/>，
/// 命中白名单后再叠加公网地址校验（纵深防御）。</item>
/// </list>
/// </summary>
public enum OutboundMode
{
    /// <summary>禁止出站</summary>
    Disabled,

    /// <summary>仅公网地址校验</summary>
    PublicOnly,

    /// <summary>白名单 + 公网地址校验</summary>
    AllowList,
}

/// <summary>
/// 出站策略（配置节 <c>Outbound</c>）：三处"向外部 URL 发请求"的能力共用同一套判定，
/// 避免各模块各写一份白名单匹配与公网校验（改一处漏两处）。
/// <para>
/// 默认值与历史行为一致：工作流连接器/表单数据源原先"空白名单 = 仅公网校验"，故默认 <see cref="OutboundMode.PublicOnly"/>；
/// AI 远程文件原先"空白名单 = 一律拒绝"，故默认 <see cref="OutboundMode.Disabled"/>。
/// </para>
/// </summary>
public sealed class OutboundPolicyOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Outbound";

    /// <summary>工作流自动化连接器出站</summary>
    public OutboundTargetOptions Workflow { get; set; } = new() { Mode = OutboundMode.PublicOnly };

    /// <summary>工作流表单远程数据源出站</summary>
    public OutboundTargetOptions FormOptions { get; set; } = new() { Mode = OutboundMode.PublicOnly };

    /// <summary>AI 远程文件解析出站（同时是该能力的总开关：Disabled 即不启用）</summary>
    public OutboundTargetOptions AiRemoteFile { get; set; } = new() { Mode = OutboundMode.Disabled };

    /// <summary>
    /// 外部文档解析器出站（MinerU/Docling）：默认 Disabled；
    /// 解析器多为内网部署，开放时用 AllowList 登记主机即可，不走公网地址校验。
    /// </summary>
    public OutboundTargetOptions AiParser { get; set; } = new() { Mode = OutboundMode.Disabled };

    /// <summary>
    /// Web 搜索/抓取出站：默认 Disabled（同时是 Web 搜索工具的总开关）；
    /// 与 <c>Ai:WebSearch:Enabled</c> 取 AND，避免只开一处仍出站。
    /// </summary>
    public OutboundTargetOptions AiWebSearch { get; set; } = new() { Mode = OutboundMode.Disabled };

    /// <summary>
    /// AI 判定头出站（Ai:Rag:Judge:Head=remote）：默认 PublicOnly（公网地址校验防 SSRF）；
    /// 需要收紧到指定判定服务时用 AllowList 登记主机。
    /// </summary>
    public OutboundTargetOptions AiDecisionHead { get; set; } = new() { Mode = OutboundMode.PublicOnly };
}

/// <summary>单个出站目标的策略</summary>
public sealed class OutboundTargetOptions
{
    /// <summary>模式；<see cref="OutboundMode.AllowList"/> 时必须登记白名单</summary>
    public OutboundMode Mode { get; set; } = OutboundMode.PublicOnly;

    /// <summary>
    /// 主机白名单（支持 <c>*.example.com</c> 通配；大小写不敏感）。
    /// 仅 <see cref="OutboundMode.AllowList"/> 生效；其他模式必须为空（防止"以为开了"）。
    /// </summary>
    public string[] AllowedHosts { get; set; } = [];
}
