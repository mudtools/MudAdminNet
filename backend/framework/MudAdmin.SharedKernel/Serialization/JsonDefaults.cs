using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MudAdmin.SharedKernel.Serialization;

/// <summary>
/// JSON 序列化参数唯一来源（docs/需求说明-01-系统基础设施.md §FR-16）：
/// <list type="bullet">
/// <item><see cref="Web"/>：跨边界内部载荷（Redis/SSE/站内信/AI 工具输出/跨进程消息），camelCase + 忽略 null；</item>
/// <item><see cref="Storage"/>：落库/确定性口径（发件箱/Quartz/工作流变量与定义/MCP 参数），camelCase + 保留 null；</item>
/// <item><see cref="LocalFile"/>：人读本地文件（安装状态/报告/配置写出），缩进 + 中文不转义。</item>
/// </list>
/// 不变式：profile 一律不设置 <see cref="JsonSerializerOptions.DictionaryKeyPolicy"/>——基础设施存在任意键字典
/// （Quartz wfContext、翻译缓存键等），字典键 camelCase 只允许出现在表现层管线。
/// 需要额外开关时使用 <c>Create*</c> 工厂，禁止在调用点直接 <c>new JsonSerializerOptions()</c>。
/// </summary>
public static class JsonDefaults
{
    /// <summary>web 边界内部载荷：camelCase + 忽略 null</summary>
    public static readonly JsonSerializerOptions Web = CreateWeb();

    /// <summary>落库/确定性口径：camelCase + 保留 null</summary>
    public static readonly JsonSerializerOptions Storage = CreateStorage();

    /// <summary>人读本地文件：camelCase + 忽略 null + 缩进 + 中文不转义</summary>
    public static readonly JsonSerializerOptions LocalFile = CreateLocalFile();

    /// <summary>在 web 口径上追加自定义选项</summary>
    public static JsonSerializerOptions CreateWeb(Action<JsonSerializerOptions>? configure = null)
        => Build(JsonIgnoreCondition.WhenWritingNull, indented: false, relaxed: false, configure);

    /// <summary>在 storage 口径上追加自定义选项</summary>
    public static JsonSerializerOptions CreateStorage(Action<JsonSerializerOptions>? configure = null)
        => Build(JsonIgnoreCondition.Never, indented: false, relaxed: false, configure);

    /// <summary>在 local-file 口径上追加自定义选项</summary>
    public static JsonSerializerOptions CreateLocalFile(Action<JsonSerializerOptions>? configure = null)
        => Build(JsonIgnoreCondition.WhenWritingNull, indented: true, relaxed: true, configure);

    private static JsonSerializerOptions Build(JsonIgnoreCondition ignoreCondition, bool indented, bool relaxed,
        Action<JsonSerializerOptions>? configure)
    {
        // JsonSerializerDefaults.Web 已含 camelCase + 读取大小写不敏感 + AllowReadingFromString。
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = ignoreCondition,
            WriteIndented = indented,
            Encoder = relaxed ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping : JavaScriptEncoder.Default
        };
        configure?.Invoke(options);
        return options;
    }
}
