namespace MudAdmin.ArchTests;

/// <summary>
/// AI 知识库宿主装配门禁：凡注册 <c>AddMudAdminAiKnowledgeModule</c>（承载索引能力）的宿主，
/// 必须同时装配外部解析器与多模态引用抽取。否则索引落在该宿主时会静默回落本地引擎或丢失媒体引用，
/// 与库配置/治理端展示不一致。
/// </summary>
public sealed class AiKnowledgeHostCompositionArchitectureTests
{
    private const string ModuleRegistration = "AddMudAdminAiKnowledgeModule(";
    private const string Documents = "AddMudAdminDocuments(";
    private const string ExternalParsers = "AddMudAdminExternalDocumentParsers(";
    private const string MediaRefs = "AddMudAdminMediaRefs(";

    [Fact]
    public void 承载知识索引的宿主必须装配外部解析器与媒体引用()
    {
        var hosts = Directory.EnumerateDirectories(Path.Combine(ArchScan.BackendRoot, "hosts"),
                "MudAdmin.*", SearchOption.TopDirectoryOnly)
            .Where(directory => directory.EndsWith("Worker", StringComparison.Ordinal)
                                || directory.EndsWith("Api", StringComparison.Ordinal)
                                || directory.EndsWith("AiWorker", StringComparison.Ordinal)
                                || directory.EndsWith("AIWorker", StringComparison.Ordinal))
            .ToArray();
        Assert.True(hosts.Length > 0, "未找到任何执行宿主目录");

        var offenders = new List<string>();
        foreach (var host in hosts)
        {
            var sources = ArchScan.Snapshots(host)
                .Where(snapshot => snapshot.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .Select(snapshot => (snapshot.Path, Text: string.Join(Environment.NewLine, snapshot.Lines)))
                .ToArray();
            if (!sources.Any(pair => pair.Text.Contains(ModuleRegistration, StringComparison.Ordinal)))
            {
                continue;
            }
            foreach (var (path, text) in sources)
            {
                if (!text.Contains(ModuleRegistration, StringComparison.Ordinal))
                {
                    continue;
                }
                if (!text.Contains(Documents, StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(path)}: 缺少 {Documents}");
                }
                if (!text.Contains(ExternalParsers, StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(path)}: 缺少 {ExternalParsers}");
                }
                if (!text.Contains(MediaRefs, StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(path)}: 缺少 {MediaRefs}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "承载 AIKnowledge 索引的宿主装配不完整：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }
}
