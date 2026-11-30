namespace MudAdmin.ArchTests;

/// <summary>
/// 智能体编排门禁（docs/ai-capability-completion-plan.md M2-E）：编排来源唯一——发布快照 + 知识/MCP 归一关系表。
/// 旧部署级编排开关（多智能体、专家路由）与未实现字段（Web Search、Rerank）已整体删除，
/// 由本守卫阻止其回流成第二套运行时分支或仅存于配置的空转能力。
/// </summary>
public class AiOrchestrationArchitectureTests
{
    /// <summary>守卫自身文件名：断言清单里必须写出被禁符号，扫描时跳过以避免自我命中。</summary>
    private const string GuardFileName = nameof(AiOrchestrationArchitectureTests) + ".cs";

    private static readonly string[] ForbiddenSymbols =
    [
        "UseMultiAgent",
        "UseSpecialistRouting",
        "SpecialistRouter",
        "MultiAgentAssistantWorkflow",
    ];

    [Fact]
    public void 旧多智能体与专家路由符号不得回流()
    {
        var root = LocateBackendRoot();
        var offenders = new List<string>();

        foreach (var projectRoot in new[] { "framework", "modules", "hosts", "workers", "tests" })
        {
            var directory = Path.Combine(root, projectRoot);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (IsBuildOutput(file) || string.Equals(Path.GetFileName(file), GuardFileName, StringComparison.Ordinal))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var index = 0; index < lines.Length; index++)
                {
                    foreach (var symbol in ForbiddenSymbols)
                    {
                        if (lines[index].Contains(symbol, StringComparison.Ordinal))
                        {
                            offenders.Add($"{Path.GetRelativePath(root, file)}:{index + 1} → {symbol}");
                        }
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "编排策略只能来自智能体发布快照，旧多智能体/专家路由符号不得回流，违规清单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    private static bool IsBuildOutput(string path)
    {
        var normalized = path.Replace('\\', '/');
        return normalized.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>bin/Debug/net10.0/ 向上 5 级 = backend/（与 DependencyTests 保持一致）</summary>
    private static string LocateBackendRoot()
        => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
}
