namespace MudAdmin.ArchTests;

/// <summary>
/// 智能体编排门禁（docs/需求说明-05-AI.md）：编排来源唯一——发布快照 + 知识/MCP 归一关系表。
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
        var offenders = new List<string>();
        var scanned = 0;

        foreach (var directory in new[] { "framework", "modules", "hosts", "tests" })
        {
            var root = Path.Combine(ArchScan.BackendRoot, directory);
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var source in ArchScan.Snapshots(root))
            {
                if (string.Equals(Path.GetFileName(source.Path), GuardFileName, StringComparison.Ordinal))
                {
                    continue;
                }

                scanned++;
                for (var index = 0; index < source.Lines.Length; index++)
                {
                    foreach (var symbol in ForbiddenSymbols)
                    {
                        if (source.Lines[index].Contains(symbol, StringComparison.Ordinal))
                        {
                            offenders.Add($"{Path.GetRelativePath(ArchScan.BackendRoot, source.Path)}:{index + 1} → {symbol}");
                        }
                    }
                }
            }
        }

        Assert.True(scanned > 1000, $"扫描文件数异常（{scanned}），禁止「扫不到文件 = 通过」。");
        Assert.True(offenders.Count == 0,
            "编排策略只能来自智能体发布快照，旧多智能体/专家路由符号不得回流，违规清单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }
}
