using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;

namespace MudAdmin.Application.System;

/// <summary>AI 模型分页（GET /ai/model/list）</summary>
public sealed record GetSysAiModelPageQuery(PageQuery Page, SysAiModelQueryBo Query, string? Keyword)
    : IQuery<PageResult<SysAiModelVo>>;

/// <summary>AI 模型详情（GET /ai/model/{id}）</summary>
public sealed record GetSysAiModelQuery(long Id) : IQuery<SysAiModelVo?>;

/// <summary>
/// 模型模板预设目录（GET /ai/model/presets）：模型页「从模板快速填充」的后端唯一真源；
/// <paramref name="ModelType"/> 为空返回全部用途，否则按 Chat/Embedding/Rerank 过滤。
/// </summary>
public sealed record GetAiProviderModelPresetsQuery(string? ModelType = null)
    : IQuery<IReadOnlyList<AiProviderModelPresetVo>>;
