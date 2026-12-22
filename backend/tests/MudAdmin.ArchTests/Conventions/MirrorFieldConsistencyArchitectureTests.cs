using System.Reflection;

namespace MudAdmin.ArchTests;

/// <summary>
/// 同构镜像字段一致性门禁：登记的契约 VO/BO 与领域实体必须保持同名同字段，
/// 防止实体新增字段而响应模型漏跟（编译不红、运行期静默缺字段）。
/// 仅校验显式登记的对，差异必须列入豁免并注明理由；未登记的同构对不受约束。
/// 纯值对象 AiSkillMetadata / AiSkillResourceEntry 已下沉共享内核，两侧为同一类型，天然一致。
/// </summary>
public sealed class MirrorFieldConsistencyArchitectureTests
{
    /// <summary>审计列由 AOP 统一写入，输出模型按惯例不回传。</summary>
    private static readonly string[] AuditFields = ["CreateBy", "CreateDept", "CreateTime", "UpdateBy",
        "UpdateTime", "DelFlag"];

    /// <summary>
    /// 镜像对清单：契约类型、实体类型、契约侧允许多出的字段、实体侧允许多出的字段（审计列除外）、差异理由。
    /// </summary>
    private static readonly (string Contract, string Domain, string[] ContractOnly, string[] DomainOnly,
        string Note)[] Pairs =
    [
        ("MudAdmin.Api.Contracts.Dtos.System.SysOperLogVo", "MudAdmin.Domain.System.SysOperLog", [], [],
            "字段与实体同名同序"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysLoginInfoVo", "MudAdmin.Domain.System.SysLoginInfo", [], [],
            "字段与实体一一对应"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysSocialVo", "MudAdmin.Domain.System.SysSocial", [], [],
            "字段与实体 1:1"),
        ("MudAdmin.Api.Contracts.Dtos.Tool.GenTableColumnVo", "MudAdmin.Domain.Tool.GenTableColumn", [], [],
            "字段与实体同名同序"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysOssConfigVo", "MudAdmin.Domain.System.SysOssConfig", [], [],
            "与 Bo 同源于实体"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysOssConfigBo", "MudAdmin.Domain.System.SysOssConfig", [], [],
            "与 Vo 同源于实体"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysBusinessAppScopeVo", "MudAdmin.Domain.System.SysBusinessAppScope",
            [], [], "字段与实体 1:1"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysNoticeBo", "MudAdmin.Domain.System.SysNotice", [], [],
            "新增/修改入参只回传业务字段"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysNoticeVo", "MudAdmin.Domain.System.SysNotice",
            ["CreateByName"], [], "CreateByName 由翻译管线回填"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysOssVo", "MudAdmin.Domain.System.SysOss",
            ["CreateByName"], [], "CreateByName 由翻译管线回填"),
        ("MudAdmin.Api.Contracts.Dtos.System.SysAiPromptVersionVo", "MudAdmin.Domain.AI.SysAiPromptVersion",
            ["ContentLength"], ["Id", "PromptId"], "ContentLength 由正文长度计算；列表视图有意省略主外键")
    ];

    private static readonly Assembly ContractsAssembly =
        typeof(MudAdmin.Api.Contracts.Dtos.System.SysOperLogVo).Assembly;

    private static readonly Assembly DomainAssembly = typeof(MudAdmin.Domain.System.SysOperLog).Assembly;

    [Fact]
    public void 镜像判据应命中典型样本()
    {
        var voProps = DataProperties(ContractsAssembly.GetType(Pairs[0].Contract)!);
        Assert.Contains("OperId", voProps);
        Assert.DoesNotContain("Target", voProps);

        // SysOperLog 无审计列，改用 SysSocial 验证审计字段只存在于实体侧
        var socialProps = DataProperties(DomainAssembly.GetType(Pairs[2].Domain)!);
        Assert.Contains("CreateBy", socialProps);
        Assert.DoesNotContain("CreateBy", DataProperties(ContractsAssembly.GetType(Pairs[2].Contract)!));
    }

    [Fact]
    public void 登记镜像对的字段集合应保持一致()
    {
        var offenders = new List<string>();
        foreach (var pair in Pairs)
        {
            var contractType = ContractsAssembly.GetType(pair.Contract);
            var domainType = DomainAssembly.GetType(pair.Domain);
            if (contractType is null || domainType is null)
            {
                offenders.Add($"{pair.Contract} / {pair.Domain} 类型未能解析，清单可能拼写有误");
                continue;
            }

            var contractProps = DataProperties(contractType);
            var domainProps = DataProperties(domainType);
            var contractOnly = contractProps
                .Except(domainProps, StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
            var domainOnly = domainProps
                .Except(contractProps, StringComparer.Ordinal)
                .Except(AuditFields, StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            var missedInContract = contractOnly
                .Where(name => !pair.ContractOnly.Contains(name, StringComparer.Ordinal)).ToList();
            if (missedInContract.Count > 0)
            {
                offenders.Add($"{pair.Contract} 存在实体没有的字段未豁免：{string.Join(", ", missedInContract)}");
            }

            var missedInDomain = domainOnly
                .Where(name => !pair.DomainOnly.Contains(name, StringComparer.Ordinal)).ToList();
            if (missedInDomain.Count > 0)
            {
                offenders.Add($"{pair.Domain} 存在契约没有的字段未豁免：{string.Join(", ", missedInDomain)}");
            }

            var staleContractIgnores = pair.ContractOnly
                .Where(name => !contractOnly.Contains(name, StringComparer.Ordinal)).ToList();
            if (staleContractIgnores.Count > 0)
            {
                offenders.Add($"{pair.Contract} 豁免了并未多出的字段（请同步清理清单）：{string.Join(", ", staleContractIgnores)}");
            }

            var staleDomainIgnores = pair.DomainOnly
                .Where(name => !domainOnly.Contains(name, StringComparer.Ordinal)).ToList();
            if (staleDomainIgnores.Count > 0)
            {
                offenders.Add($"{pair.Domain} 豁免了并未多出的字段（请同步清理清单）：{string.Join(", ", staleDomainIgnores)}");
            }
        }

        Assert.True(offenders.Count == 0,
            "镜像字段漂移（新增字段须同步，豁免须带理由；修改清单即人工审查签字）：\n  "
            + string.Join("\n  ", offenders));
    }

    /// <summary>数据字段口径：公开实例且可写（含 init），排除只读计算属性与静态成员。</summary>
    private static HashSet<string> DataProperties(Type type)
    {
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is not null && !property.GetMethod!.IsStatic)
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
    }
}
