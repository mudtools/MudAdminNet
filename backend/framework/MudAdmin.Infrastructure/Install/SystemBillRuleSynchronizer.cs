using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.Infrastructure.Install;

/// <summary>
/// 系统内置业务编码规则补齐：DOC / AIKB / KBDOC 三条唯一规则与计数器按编码幂等创建。
/// 只补缺失与恢复软删，不覆盖管理员对名称/分类等展示字段的调整（模板与唯一标志由命令侧冻结）。
/// </summary>
internal static class SystemBillRuleSynchronizer
{
    private static readonly (string Code, string Name, string Remark, BillCodeSegment[] Segments)[] Definitions =
    [
        (SystemBillRuleCodes.Document, "文档编号", "系统内置：文档中心文档编码",
        [
            new BillCodeSegment { Kind = BillCodeSegmentKind.Literal, Value = "DOC-" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Date, Format = "yyyyMMdd" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Literal, Value = "-" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Serial, Width = 6, Start = 1, Step = 1, Reset = "yearly" }
        ]),
        (SystemBillRuleCodes.AiKnowledge, "知识库编号", "系统内置：AI 知识库编码",
        [
            new BillCodeSegment { Kind = BillCodeSegmentKind.Literal, Value = "KB-" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Date, Format = "yyyyMM" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Literal, Value = "-" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Serial, Width = 4, Start = 1, Step = 1, Reset = "yearly" }
        ]),
        (SystemBillRuleCodes.AiKnowledgeDocument, "知识库文档编号", "系统内置：AI 知识库文档编码",
        [
            new BillCodeSegment { Kind = BillCodeSegmentKind.Literal, Value = "KBDOC-" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Date, Format = "yyyyMMdd" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Literal, Value = "-" },
            new BillCodeSegment { Kind = BillCodeSegmentKind.Serial, Width = 6, Start = 1, Step = 1, Reset = "yearly" }
        ])
    ];

    /// <summary>返回本次实际补齐/恢复的行数，供启动日志判断是否需要提示。</summary>
    public static async Task<int> SyncAsync(IFreeSql fsql, IIdGenerator idGenerator, DateTime nowUtc,
        CancellationToken ct)
    {
        // 自动同步关闭且表尚未建好时跳过：规则补齐不能反过来阻断安装/启动同步。
        if (!fsql.DbFirst.ExistsTable("sys_bill_rule") || !fsql.DbFirst.ExistsTable("sys_bill_rule_sequence"))
        {
            return 0;
        }

        var repaired = 0;
        foreach (var definition in Definitions)
        {
            // 含逻辑删除行：编码唯一索引带 del_flag，直接按编码重插会与墓碑行冲突；先恢复再补计数器。
            var rule = await fsql.Select<SysBillRule>()
                .DisableGlobalFilter()
                .Where(item => item.RuleCode == definition.Code)
                .FirstAsync(ct);
            if (rule is null)
            {
                var created = SysBillRule.Create(definition.Code, definition.Name, "system", definition.Segments,
                    SystemConstants.Yes, null, SystemConstants.Normal, 0, definition.Remark);
                created.Id = idGenerator.NextId();
                created.CreateDept = InstallSeedData.RootDeptId;
                created.CreateBy = SystemConstants.SuperAdminUserId;
                created.CreateTime = nowUtc;
                await fsql.Insert(created).ExecuteAffrowsAsync(ct);
                rule = await fsql.Select<SysBillRule>()
                    .Where(item => item.RuleCode == definition.Code)
                    .FirstAsync(ct) ?? throw new InvalidOperationException(
                    $"系统内置编号规则 {definition.Code} 创建后未能读取");
                repaired++;
            }
            else if (rule.DelFlag != "0")
            {
                await fsql.Update<SysBillRule>()
                    .DisableGlobalFilter()
                    .Set(item => item.DelFlag, "0")
                    .Set(item => item.Status, SystemConstants.Normal)
                    .Set(item => item.UpdateTime, nowUtc)
                    .Where(item => item.Id == rule.Id)
                    .ExecuteAffrowsAsync(ct);
                repaired++;
            }

            var sequenceExists = await fsql.Select<SysBillRuleSequence>()
                .Where(item => item.RuleId == rule.Id)
                .AnyAsync(ct);
            if (sequenceExists)
            {
                continue;
            }

            var sequence = SysBillRuleSequence.CreateInitial(rule);
            sequence.Id = idGenerator.NextId();
            sequence.CreateDept = InstallSeedData.RootDeptId;
            sequence.CreateBy = SystemConstants.SuperAdminUserId;
            sequence.CreateTime = nowUtc;
            await fsql.Insert(sequence).ExecuteAffrowsAsync(ct);
            repaired++;
        }
        return repaired;
    }
}
