using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.System;

// 读侧实现位于 Infrastructure/ReadModels/System/SysSensitiveTermRuleQueryHandlers.cs。

/// <summary>分页查询敏感词规则（术语/别名模糊、启停等值、关键字跨列）。</summary>
public sealed record GetSysSensitiveTermRulePageQuery(
    PageQuery Page,
    string? Term,
    string? Alias,
    bool? Enabled,
    string? Keyword) : IQuery<PageResult<SysSensitiveTermRuleVo>>;

/// <summary>敏感词规则详情。</summary>
public sealed record GetSysSensitiveTermRuleQuery(long RuleId) : IQuery<SysSensitiveTermRuleVo?>;
