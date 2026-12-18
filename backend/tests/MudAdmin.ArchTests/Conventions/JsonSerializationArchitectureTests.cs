using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using MudAdmin.Api.Serialization.Json;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.ArchTests;

/// <summary>
/// JSON 配置门禁（docs/需求说明-01-系统基础设施.md）：
/// 1) 调用点禁止直接 <c>new JsonSerializerOptions(...)</c>，统一走 <see cref="JsonDefaults"/> 或表示层 <see cref="MudAdminJsonOptions"/>；
/// 2) 调 <c>JsonSerializer.Serialize/Deserialize</c> 的文件必须显式引用统一配置档（白名单只保留协议解析与边界读取）；
/// 3) 三档配置的不变量：共享档不得设置 DictionaryKeyPolicy（会破坏检索/工作流上下文等任意键字典）。
/// 判据按源码扫描，新增文件无需登记即可生效。
/// </summary>
public sealed class JsonSerializationArchitectureTests
{
    /// <summary>允许直接构造 JsonSerializerOptions 的文件（配置档本身 + 安装器读配置的边界解析；条目须锚定到工程目录防同名文件误豁免）</summary>
    private static readonly string[] ConstructorWhitelist =
    [
        "/MudAdmin.SharedKernel/Serialization/JsonDefaults.cs",
        "/MudAdmin.Api/Serialization/Json/MudAdminJsonOptions.cs",
        "/MudAdmin.Install/InstallConfigWriter.cs"
    ];

    /// <summary>允许不引用统一配置档就调用 JSON 序列化 API 的文件（条目须锚定到工程目录防同名文件误豁免）</summary>
    private static readonly string[] SerializationWhitelist =
    [
        "/MudAdmin.SharedKernel/Serialization/JsonDefaults.cs",
        "/MudAdmin.Api/Serialization/Json/MudAdminJsonOptions.cs",
        // MCP 协议报文必须使用 MCP SDK 自己的序列化口径（McpJsonUtilities.DefaultOptions）
        "/MudAdmin.Api/Ai/McpEndpoint.cs",
        // 只做 JsonElement/JsonDocument 解析，不产生自定义序列化参数
        "/Workflow/Core/Domain/WorkflowJson.cs",
        // 使用 HTTP 管道注入的 JsonOptions（即 MudAdminJsonOptions.Apply 的产物）
        "/MudAdmin.Api/Controllers/Ai/AiChatController.cs",
        // 草稿预览 SSE 与 /ai/chat/stream 同口径：同一份管道注入 JsonOptions
        "/MudAdmin.Api/Controllers/Ai/AiAgentController.cs",
        // 安装器读取外部写入的配置：边界解析，嗅探大小写/注释等宽松语义
        "/MudAdmin.Install/InstallConfigWriter.cs"
    ];

    /// <summary>直接构造配置的判据（含目标类型推断 new(JsonSerializerDefaults.Web)）</summary>
    private static readonly Regex ConstructorPattern = new(
        "new\\s+JsonSerializerOptions\\b|new\\s*\\(\\s*JsonSerializerDefaults\\.",
        RegexOptions.Compiled);

    /// <summary>JSON 序列化 API 调用判据</summary>
    private static readonly Regex SerializationCallPattern = new(
        "JsonSerializer\\.(Serialize|Deserialize|SerializeToElement|SerializeToUtf8Bytes|SerializeToNode|DeserializeAsync|SerializeAsync)\\s*[<(]",
        RegexOptions.Compiled);

    /// <summary>统一配置档的「代码级」引用判据：必须是标识符使用，注释提及不算（否则注释放行整个文件）</summary>
    private static readonly Regex ConfigReferencePattern = new(
        "\\b(JsonDefaults|MudAdminJsonOptions)\\b",
        RegexOptions.Compiled);

    [Fact]
    public void 构造判据应命中典型样本()
    {
        Assert.Matches(ConstructorPattern, "var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);");
        Assert.Matches(ConstructorPattern, "private static readonly JsonSerializerOptions O = new(JsonSerializerDefaults.Web);");
        Assert.Matches(ConstructorPattern, "var o = new JsonSerializerOptions { WriteIndented = true };");
        Assert.DoesNotMatch(ConstructorPattern, "private static readonly JsonSerializerOptions O = JsonDefaults.Web;");
        Assert.DoesNotMatch(ConstructorPattern, "services.Configure<JsonOptions>(o => MudAdminJsonOptions.Apply(o.JsonSerializerOptions));");
    }

    [Fact]
    public void 配置档引用判据应识别代码级引用且不认注释()
    {
        Assert.Matches(ConfigReferencePattern, "JsonSerializer.Serialize(value, JsonDefaults.Web);");
        Assert.Matches(ConfigReferencePattern, "var options = MudAdminJsonOptions.Create();");
        // 注释里提及统一配置档不构成引用（扫描侧先剔注释行再匹配）
        Assert.False(IsConfigReferenced(new SourceText("t.cs", ["// 请改用 JsonDefaults.Web（见平台约定）"])));
        Assert.True(IsConfigReferenced(new SourceText("t.cs", ["var payload = JsonSerializer.Serialize(value, JsonDefaults.Web);"])));
    }

    [Fact]
    public void 序列化调用判据应命中典型样本()
    {
        Assert.Matches(SerializationCallPattern, "JsonSerializer.Serialize(payload, JsonDefaults.Web)");
        Assert.Matches(SerializationCallPattern, "JsonSerializer.Deserialize<T>(json, options)");
        Assert.Matches(SerializationCallPattern, "JsonSerializer.SerializeAsync(stream, value, options)");
        Assert.DoesNotMatch(SerializationCallPattern, "JsonDefaults.Serialize(value);");
    }

    [Fact]
    public void 三档配置应满足不变量()
    {
        Assert.Equal(JsonNamingPolicy.CamelCase, JsonDefaults.Web.PropertyNamingPolicy);
        Assert.Equal(JsonNamingPolicy.CamelCase, JsonDefaults.Storage.PropertyNamingPolicy);
        Assert.Equal(JsonNamingPolicy.CamelCase, JsonDefaults.LocalFile.PropertyNamingPolicy);

        // 共享配置档绝不设置字典键策略：任意键字典（检索参数、工作流上下文）会被悄悄改名
        Assert.Null(JsonDefaults.Web.DictionaryKeyPolicy);
        Assert.Null(JsonDefaults.Storage.DictionaryKeyPolicy);
        Assert.Null(JsonDefaults.LocalFile.DictionaryKeyPolicy);

        Assert.Equal(JsonIgnoreCondition.WhenWritingNull, JsonDefaults.Web.DefaultIgnoreCondition);
        Assert.Equal(JsonIgnoreCondition.Never, JsonDefaults.Storage.DefaultIgnoreCondition);
        Assert.Equal(JsonIgnoreCondition.WhenWritingNull, JsonDefaults.LocalFile.DefaultIgnoreCondition);

        Assert.False(JsonDefaults.Web.WriteIndented);
        Assert.False(JsonDefaults.Storage.WriteIndented);
        Assert.True(JsonDefaults.LocalFile.WriteIndented);
        Assert.Same(JavaScriptEncoder.UnsafeRelaxedJsonEscaping, JsonDefaults.LocalFile.Encoder);

        var configured = JsonDefaults.CreateWeb(o => o.WriteIndented = true);
        Assert.True(configured.WriteIndented);
        Assert.Null(configured.DictionaryKeyPolicy);
    }

    [Fact]
    public void 表示层配置应包含长整型字符串化与字典键驼峰()
    {
        var presentation = MudAdminJsonOptions.Create();
        Assert.Equal(JsonNamingPolicy.CamelCase, presentation.DictionaryKeyPolicy);
        Assert.Contains(presentation.Converters, converter => converter is LongToStringConverter);
    }

    [Fact]
    public void 业务代码不得直接构造JsonSerializerOptions()
    {
        var (files, offenders) = ScanSourceFiles(ConstructorPattern, ConstructorWhitelist, static _ => true);

        Assert.True(files > 300, $"扫描文件数异常（{files}），禁止「扫不到文件 = 通过」。");
        Assert.True(offenders.Count == 0,
            "JSON 配置必须来自 JsonDefaults（共享层）或 MudAdminJsonOptions（表示层），" +
            "禁止在调用点 new JsonSerializerOptions；确需自定义开关请用 JsonDefaults.CreateWeb/CreateStorage/CreateLocalFile：\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void 序列化调用必须引用统一配置档()
    {
        var (files, offenders) = ScanSourceFiles(SerializationCallPattern, SerializationWhitelist, IsConfigReferenced);

        Assert.True(files > 300, $"扫描文件数异常（{files}），禁止「扫不到文件 = 通过」。");
        Assert.True(offenders.Count == 0,
            "调用 JsonSerializer 的文件必须显式传入 JsonDefaults 配置档（或经 MudAdminJsonOptions 注入），" +
            "避免默认参数漂移；协议/边界解析确需独立口径时加入白名单并写明理由：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>统一扫描：调用方给出命中判据与「命中后是否放行」的判定（构造判据恒不放行，调用判据查配置档引用）。</summary>
    private static (int Files, List<string> Offenders) ScanSourceFiles(
        Regex pattern, IReadOnlyList<string> whitelist, Func<SourceText, bool> satisfied)
    {
        var scanned = 0;
        var offenders = new List<string>();
        foreach (var directory in SourceDirectories())
        {
            foreach (var source in ArchScan.Snapshots(directory))
            {
                scanned++;
                if (IsWhitelisted(source.Path, whitelist))
                {
                    continue;
                }

                if (!source.Lines.Any(pattern.IsMatch))
                {
                    continue;
                }

                if (!satisfied(source))
                {
                    offenders.Add(Path.GetRelativePath(ArchScan.BackendRoot, source.Path).Replace('\\', '/'));
                }
            }
        }

        return (scanned, offenders);
    }

    private static bool IsConfigReferenced(SourceText source)
        => source.Lines
            .Where(line => !IsComment(line))
            .Any(ConfigReferencePattern.IsMatch);

    private static IEnumerable<string> SourceDirectories()
    {
        yield return Path.Combine(ArchScan.BackendRoot, "framework");
        yield return Path.Combine(ArchScan.BackendRoot, "modules");
        foreach (var host in ArchScan.ExecutionHosts)
        {
            yield return ArchScan.HostRoot(host);
        }
    }

    private static bool IsWhitelisted(string file, IReadOnlyList<string> whitelist)
    {
        var normalized = file.Replace('\\', '/');
        return whitelist.Any(allowed => normalized.EndsWith(allowed, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed is ['/', '/', ..]
            || trimmed.StartsWith('*')
            || trimmed.StartsWith("/*", StringComparison.Ordinal);
    }
}
