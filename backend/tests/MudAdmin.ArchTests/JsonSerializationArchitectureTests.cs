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
    /// <summary>允许直接构造 JsonSerializerOptions 的文件（配置档本身 + 安装器读配置的边界解析）</summary>
    private static readonly string[] ConstructorWhitelist =
    [
        "/Serialization/JsonDefaults.cs",
        "/Serialization/Json/MudAdminJsonOptions.cs",
        "/MudAdmin.Install/InstallConfigWriter.cs"
    ];

    /// <summary>允许不引用统一配置档就调用 JSON 序列化 API 的文件</summary>
    private static readonly string[] SerializationWhitelist =
    [
        "/Serialization/JsonDefaults.cs",
        "/Serialization/Json/MudAdminJsonOptions.cs",
        // MCP 协议报文必须使用 MCP SDK 自己的序列化口径（McpJsonUtilities.DefaultOptions）
        "/Ai/McpEndpoint.cs",
        // 只做 JsonElement/JsonDocument 解析，不产生自定义序列化参数
        "/Domain/WorkflowJson.cs",
        // 使用 HTTP 管道注入的 JsonOptions（即 MudAdminJsonOptions.Apply 的产物）
        "/Controllers/Ai/AiChatController.cs",
        // 草稿预览 SSE 与 /ai/chat/stream 同口径：同一份管道注入 JsonOptions
        "/Controllers/Ai/AiAgentController.cs",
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

    /// <summary>金丝雀自证：构造判据必须命中典型样本，且不误伤工厂方法</summary>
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
        var offenders = ScanSourceFiles(ConstructorPattern, ConstructorWhitelist);

        Assert.True(offenders.Count == 0,
            "JSON 配置必须来自 JsonDefaults（共享层）或 MudAdminJsonOptions（表示层），" +
            "禁止在调用点 new JsonSerializerOptions；确需自定义开关请用 JsonDefaults.CreateWeb/CreateStorage/CreateLocalFile：\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void 序列化调用必须引用统一配置档()
    {
        var offenders = new List<string>();
        foreach (var (file, lines) in EnumerateSourceFiles())
        {
            if (IsWhitelisted(file, SerializationWhitelist))
            {
                continue;
            }

            var content = string.Join('\n', lines);
            if (!SerializationCallPattern.IsMatch(content))
            {
                continue;
            }

            if (!content.Contains("JsonDefaults", StringComparison.Ordinal)
                && !content.Contains("MudAdminJsonOptions", StringComparison.Ordinal))
            {
                offenders.Add(ToRelative(file));
            }
        }

        Assert.True(offenders.Count == 0,
            "调用 JsonSerializer 的文件必须显式传入 JsonDefaults 配置档（或经 MudAdminJsonOptions 注入），" +
            "避免默认参数漂移；协议/边界解析确需独立口径时加入白名单并写明理由：\n  " +
            string.Join("\n  ", offenders));
    }

    private static List<string> ScanSourceFiles(Regex pattern, IReadOnlyList<string> whitelist)
    {
        var offenders = new List<string>();
        foreach (var (file, lines) in EnumerateSourceFiles())
        {
            if (IsWhitelisted(file, whitelist))
            {
                continue;
            }

            for (var index = 0; index < lines.Length; index++)
            {
                if (pattern.IsMatch(lines[index]))
                {
                    offenders.Add($"{ToRelative(file)}:{index + 1} {lines[index].Trim()}");
                }
            }
        }

        return offenders;
    }

    private static IEnumerable<(string File, string[] Lines)> EnumerateSourceFiles()
    {
        var root = FindRepositoryRoot();
        string[] sourceDirectories =
        [
            Path.Combine(root, "backend", "framework"),
            Path.Combine(root, "backend", "modules"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.Api"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.JobWorker"),
            Path.Combine(root, "backend", "hosts", "MudAdmin.AiWorker")
        ];

        foreach (var directory in sourceDirectories.Where(Directory.Exists))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return (file, File.ReadAllLines(file));
            }
        }
    }

    private static bool IsWhitelisted(string file, IReadOnlyList<string> whitelist)
    {
        var normalized = file.Replace('\\', '/');
        return whitelist.Any(allowed => normalized.EndsWith(allowed, StringComparison.OrdinalIgnoreCase));
    }

    private static string ToRelative(string file)
        => Path.GetRelativePath(FindRepositoryRoot(), file).Replace('\\', '/');

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/MudAdmin.slnx）");
    }
}
