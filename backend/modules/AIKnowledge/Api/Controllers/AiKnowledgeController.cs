using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Application.Retrieval;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiKnowledge.Controllers;

[ApiController]
[Route("ai/knowledge")]
[Authorize]
public sealed class AiKnowledgeController(
    IMediator mediator,
    ICurrentUser currentUser,
    IAiKnowledgeContentReader contentReader,
    IAiKnowledgePreviewer previewer,
    IAiKnowledgeAccessGuard accessGuard,
    IDocumentTextExtractor textExtractor,
    IExcelExporter excelExporter,
    IExportNaming exportNaming,
    IAiKnowledgeRetrievalReadStore readStore,
    IOptions<AiRagOptions> ragOptions) : ControllerBase
{
    /// <summary>管理后台客户端标识；治理端原文下载不受"已被已发布智能体引用"约束。</summary>
    private const string AdminClientId = "mud-admin-2026";

    [HttpGet("limits")]
    [RequirePermission("ai:knowledge:query", "ai:knowledge:list")]
    [OperLog("知识库上传限制", BusinessType.Query, Action = "查询", Target = "知识库")]
    public R<AiKnowledgeLimitsVo> Limits()
        => R.Ok(new AiKnowledgeLimitsVo(ragOptions.Value.MaxDocumentBytes,
            textExtractor.SupportedExtensions.Order(StringComparer.Ordinal).ToArray(),
            DocumentMediaFormats.All,
            LegacyOfficeFormats.Targets.Select(pair => new LegacyOfficeTargetVo(pair.Key, pair.Value)).ToArray(),
            AiKnowledgePreviewDefaults.DefaultTopK, AiKnowledgePreviewDefaults.DefaultThreshold,
            AiKnowledgePreviewDefaults.MaxPreviewTargets));

    [HttpPost("preview")]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("知识库召回测试", BusinessType.Query, Action = "召回测试", Target = "知识库")]
    public async Task<R<AiKnowledgePreviewVo>> Preview([FromBody] AiKnowledgePreviewBo body,
        CancellationToken ct)
    {
        var knowledgeIds = await ValidatePreviewRequestAsync(body, ct);
        return R.Ok(await previewer.PreviewAsync(body with { KnowledgeIds = knowledgeIds }, ct));
    }

    /// <summary>召回测试库选择器：按 ReadBit 可见性收窄，附就绪数与停用/模型状态。</summary>
    [HttpGet("preview/targets")]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("知识库召回测试库选择", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<IReadOnlyList<AiKnowledgePreviewTargetVo>>> PreviewTargets(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgePreviewTargetsQuery(), ct));

    /// <summary>
    /// 导出召回测试结果：问题、命中块、分数与引用证据。
    /// 只导出单库预览，权限与入参口径复用召回测试；入参校验与 <see cref="Preview"/> 完全一致。
    /// </summary>
    [HttpPost("{id:long}/preview/export")]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("导出知识库召回测试", BusinessType.Export, Action = "导出", Target = "知识库", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportPreview(long id, [FromBody] AiKnowledgePreviewBo body,
        CancellationToken ct)
    {
        var request = body with { KnowledgeIds = [id] };
        await ValidatePreviewRequestAsync(request, ct);
        var preview = await previewer.PreviewAsync(request, ct);
        var rows = AiKnowledgePreviewExporter.BuildRows(preview, request.Query);
        var bytes = await excelExporter.ExportDynamicAsync(
            AiKnowledgePreviewExporter.Headers, rows, "召回测试", ct);
        return ExcelFile(bytes, $"召回测试-{id}");
    }

    /// <summary>
    /// 多库召回测试导出：入参校验与单库导出完全一致，仅放开多库；
    /// 结果行沿用 <see cref="AiKnowledgePreviewExporter"/>（含「知识库」列），不新起第二套口径。
    /// </summary>
    [HttpPost("preview/export")]
    [RepeatSubmit]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("导出多库知识库召回测试", BusinessType.Export, Action = "导出", Target = "知识库", IsSaveResponseData = false)]
    public async Task<FileContentResult> ExportPreviewMulti([FromBody] AiKnowledgePreviewBo body,
        CancellationToken ct)
    {
        var knowledgeIds = await ValidatePreviewRequestAsync(body, ct);
        var request = body with { KnowledgeIds = knowledgeIds };
        var preview = await previewer.PreviewAsync(request, ct);
        var rows = AiKnowledgePreviewExporter.BuildRows(preview, request.Query);
        var bytes = await excelExporter.ExportDynamicAsync(
            AiKnowledgePreviewExporter.Headers, rows, "召回测试", ct);
        return ExcelFile(bytes, $"召回测试-{knowledgeIds.Length}个库");
    }

    [HttpGet("list")]
    [RequirePermission("ai:knowledge:list")]
    [OperLog("查询知识库", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<PageResult<AiKnowledgeVo>>> List([FromQuery] PageQuery page,
        [FromQuery] string? name, [FromQuery] string? status, [FromQuery] string? keyword,
        [FromQuery] IReadOnlyList<long>? ids, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgePageQuery(page, name, status, keyword, ids), ct));

    [HttpGet("embedding-models")]
    [RequirePermission("ai:knowledge:list")]
    [OperLog("查询向量模型", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<IReadOnlyList<AiKnowledgeEmbeddingModelOption>>> EmbeddingModels(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeEmbeddingModelsQuery(), ct));

    /// <summary>召回测试（query）与表单编辑（list）都需要重排模型选项，双码 any-of 覆盖两类角色。</summary>
    [HttpGet("rerank-models")]
    [RequirePermission("ai:knowledge:query", "ai:knowledge:list")]
    [OperLog("查询重排模型", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<IReadOnlyList<AiKnowledgeRerankModelOption>>> RerankModels(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeRerankModelsQuery(), ct));

    /// <summary>Vision 档视觉模型选项：只返回聊天类型且声明支持视觉输入的启用模型。</summary>
    [HttpGet("vision-models")]
    [RequirePermission("ai:knowledge:list")]
    [OperLog("查询视觉模型", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<IReadOnlyList<AiKnowledgeVisionModelOption>>> VisionModels(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeVisionModelsQuery(), ct));

    [HttpGet("{id:long}")]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("知识库详情", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<AiKnowledgeVo?>> Get(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeQuery(id), ct));

    [HttpPost]
    [RequirePermission("ai:knowledge:add")]
    [OperLog("新增知识库", BusinessType.Insert, Action = "新增", Target = "知识库")]
    public async Task<R<long>> Add([FromBody] AiKnowledgeBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddAiKnowledgeCommand(body), ct));

    [HttpPut]
    [RequirePermission("ai:knowledge:edit")]
    [OperLog("修改知识库", BusinessType.Update, Action = "修改", Target = "知识库")]
    public async Task<R<long>> Update([FromBody] AiKnowledgeUpdateBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateAiKnowledgeCommand(body), ct));

    [HttpPut("{id:long}/status")]
    [RequirePermission("ai:knowledge:status")]
    [OperLog("切换知识库状态", BusinessType.Update, Action = "启停", Target = "知识库")]
    public async Task<R<long>> SetStatus(long id, [FromBody] AiKnowledgeStatusBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SetAiKnowledgeStatusCommand(id, body.Version, body.Enabled), ct));

    [HttpDelete("{id:long}")]
    [RequirePermission("ai:knowledge:remove")]
    [OperLog("删除知识库", BusinessType.Delete, Action = "删除", Target = "知识库")]
    public async Task<R<bool>> Delete(long id, [FromQuery] int version, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiKnowledgeCommand(id, version), ct));

    [HttpGet("{id:long}/workspace")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("知识库工作台摘要", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<AiKnowledgeWorkspaceVo?>> Workspace(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeWorkspaceQuery(id), ct));

    /// <summary>库内切块管线版本列表：绑定选择器与版本历史共用；处理器内要求 ManageBit。</summary>
    [HttpGet("{id:long}/pipelines")]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("查询切块管线", BusinessType.Query, Action = "查询", Target = "切块管线")]
    public async Task<R<IReadOnlyList<AiKnowledgeChunkPipelineVo>>> Pipelines(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeChunkPipelinesQuery(id), ct));

    /// <summary>新建切块管线版本：模板固化或 DSL 白名单定义，版本号在库内递增。</summary>
    [HttpPost("{id:long}/pipelines")]
    [RequirePermission("ai:knowledge:edit")]
    [OperLog("新增切块管线", BusinessType.Insert, Action = "新增", Target = "切块管线")]
    public async Task<R<AiKnowledgeChunkPipelineVo>> AddPipeline(long id,
        [FromBody] AiKnowledgeChunkPipelineBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateAiKnowledgeChunkPipelineCommand(id, body), ct));

    /// <summary>删除库内未绑定的切块管线版本：生效中的版本需先解绑；按版本行硬删。</summary>
    [HttpDelete("{id:long}/pipelines/{pipelineVersionId:long}")]
    [RequirePermission("ai:knowledge:edit")]
    [OperLog("删除切块管线", BusinessType.Delete, Action = "删除", Target = "切块管线")]
    public async Task<R<bool>> DeletePipeline(long id, long pipelineVersionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiKnowledgeChunkPipelineCommand(id, pipelineVersionId), ct));

    /// <summary>绑定/解绑库级生效管线：绑定变化触发整库重建；重复提交同一绑定为幂等。</summary>
    [HttpPut("{id:long}/pipeline-binding")]
    [RequirePermission("ai:knowledge:edit")]
    [OperLog("绑定切块管线", BusinessType.Update, Action = "绑定", Target = "切块管线")]
    public async Task<R<bool>> BindPipeline(long id, [FromBody] AiKnowledgePipelineBindingBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new BindAiKnowledgeChunkPipelineCommand(id, body), ct));

    /// <summary>提交/清除单篇文档的人工切块边界（manual 预设），并即刻触发重跑。</summary>
    [HttpPut("{id:long}/documents/{documentId:long}/manual-boundaries")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("提交人工切块边界", BusinessType.Update, Action = "提交边界", Target = "知识文档")]
    public async Task<R<bool>> ReplaceManualBoundaries(long id, long documentId,
        [FromBody] AiKnowledgeManualBoundariesBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new ReplaceAiKnowledgeDocumentManualBoundariesCommand(id, documentId, body), ct));

    [HttpGet("{id:long}/documents")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("查询知识文档", BusinessType.Query, Action = "查询", Target = "知识文档")]
    public async Task<R<PageResult<AiKnowledgeDocumentVo>>> Documents(long id, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, [FromQuery] string? status, [FromQuery] string? vectorSyncStatus,
        [FromQuery] bool onlyFailed, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new GetAiKnowledgeDocumentsQuery(id, page, keyword, status, vectorSyncStatus, onlyFailed), ct));

    [HttpGet("{id:long}/documents/export")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("导出知识文档清单", BusinessType.Export, Action = "导出", Target = "知识文档")]
    public async Task<FileResult> ExportDocuments(long id, [FromQuery] string? keyword,
        [FromQuery] string? status, [FromQuery] string? vectorSyncStatus, [FromQuery] bool onlyFailed,
        CancellationToken ct)
    {
        var data = await mediator.Send(
            new GetAiKnowledgeDocumentExportQuery(id, keyword, status, vectorSyncStatus, onlyFailed), ct);
        var rows = data.Select(a => new List<object?>
        {
            a.Code, a.FileName, a.SourceDocumentId is null ? "直传" : "文档中心", a.Status, a.VectorSyncStatus,
            a.ChunkCount, a.FileSize, a.OcrMode, a.Attempts, a.IndexedAt, a.CreateTime
        }).ToList();
        var bytes = await excelExporter.ExportDynamicAsync(
            ["编码", "文件名称", "来源", "状态", "向量同步状态", "分段数", "大小(字节)", "解析档位", "尝试次数",
                "索引时间", "创建时间"],
            rows, "知识文档清单", ct);
        return ExcelFile(bytes, "知识文档清单");
    }

    [HttpPost("{id:long}/documents")]
    [RequirePermission("ai:knowledge:document:upload")]
    [OperLog("上传知识文档", BusinessType.Import, Action = "上传", Target = "知识文档")]
    public async Task<R<AiKnowledgeDocumentVo>> Upload(long id, IFormFile file, [FromQuery] string? ocrMode,
        [FromQuery] string? parseProfile, [FromQuery] bool? attachIndexEnabled, CancellationToken ct)
    {
        await using var content = file.OpenReadStream();
        var document = await mediator.Send(new UploadAiKnowledgeDocumentCommand(id, file.FileName, file.ContentType,
            file.Length, content, ocrMode, parseProfile, attachIndexEnabled), ct);
        return R.Ok(document);
    }

    [HttpPost("{id:long}/documents/{documentId:long}/reprocess")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("重新索引知识文档", BusinessType.Update, Action = "重新索引", Target = "知识文档")]
    public async Task<R<bool>> Reprocess(long id, long documentId, [FromBody] AiKnowledgeReprocessBo? body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new ReprocessAiKnowledgeDocumentCommand(id, documentId,
            body?.OcrMode, body?.ParseProfile, body?.KeepProofread), ct));

    [HttpGet("{id:long}/compile/health")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("查询知识编译健康", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<AiKnowledgeCompileHealthVo>> CompileHealth(long id, [FromQuery] long? documentId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCompileHealthQuery(id, documentId), ct));

    /// <summary>编译设置：图谱/本体开关（null=沿用全局），版本用于乐观并发。</summary>
    [HttpGet("{id:long}/compile/settings")]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("查询知识编译设置", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<AiKnowledgeCompileSettingsVo>> CompileSettings(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCompileSettingsQuery(id), ct));

    /// <summary>更新编译设置；开关实际变化时整库强制重编，避免半生效。</summary>
    [HttpPut("{id:long}/compile/settings")]
    [RequirePermission("ai:knowledge:edit")]
    [OperLog("更新知识编译设置", BusinessType.Update, Action = "更新设置", Target = "知识库")]
    public async Task<R<AiKnowledgeCompileSettingsVo>> UpdateCompileSettings(long id,
        [FromBody] AiKnowledgeCompileSettingsBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateAiKnowledgeCompileSettingsCommand(id, body.Version,
            body.GraphEnabled, body.OntologyEnabled, body.ClaimsEnabled, body.CompileEnabled), ct));

    /// <summary>图谱摘要：实体/关系计数、就绪概况与抽取降级（运维最小面）。</summary>
    [HttpGet("{id:long}/graph/summary")]
    [RequirePermission("ai:knowledge:query")]
    [OperLog("查询知识图谱摘要", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<AiKnowledgeGraphSummaryVo>> GraphSummary(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeGraphSummaryQuery(id), ct));

    /// <summary>编译产物：单篇文档的结构树 / 页索引 / Wiki 词条聚合，供管理端下钻核验。</summary>
    [HttpGet("{id:long}/documents/{documentId:long}/compile/artifacts")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("查询知识编译产物", BusinessType.Query, Action = "查询", Target = "知识文档")]
    public async Task<R<AiKnowledgeCompileArtifactsVo>> CompileArtifacts(long id, long documentId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCompileArtifactsQuery(id, documentId), ct));

    [HttpPost("{id:long}/documents/{documentId:long}/recompile")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("重新编译知识文档", BusinessType.Update, Action = "重新编译", Target = "知识文档")]
    public async Task<R<AiKnowledgeCompileEnqueueResult>> RecompileDocument(long id, long documentId,
        [FromQuery] bool force, CancellationToken ct)
        => R.Ok(await mediator.Send(new RecompileAiKnowledgeCompileCommand(id, documentId, force), ct));

    [HttpPost("{id:long}/recompile")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("整库重新编译", BusinessType.Update, Action = "重新编译", Target = "知识库")]
    public async Task<R<AiKnowledgeCompileEnqueueResult>> Recompile(long id, [FromQuery] bool force,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new RecompileAiKnowledgeCompileCommand(id, null, force), ct));

    [HttpPost("{id:long}/documents/{documentId:long}/cancel")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("取消知识文档索引", BusinessType.Update, Action = "取消索引", Target = "知识文档")]
    public async Task<R<bool>> CancelIndex(long id, long documentId, CancellationToken ct)
        => R.Ok(await mediator.Send(new RequestAiKnowledgeDocumentCancelCommand(id, documentId), ct));

    [HttpDelete("{id:long}/documents/{documentId:long}")]
    [RequirePermission("ai:knowledge:document:remove")]
    [OperLog("删除知识文档", BusinessType.Delete, Action = "删除", Target = "知识文档")]
    public async Task<R<bool>> DeleteDocument(long id, long documentId, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiKnowledgeDocumentCommand(id, documentId), ct));

    [HttpPost("{id:long}/documents/batch-reprocess")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("批量重新索引知识文档", BusinessType.Update, Action = "批量重新索引", Target = "知识文档")]
    public async Task<R<AiKnowledgeBatchResultVo>> BatchReprocess(long id,
        [FromBody] AiKnowledgeBatchReprocessBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new BatchReprocessAiKnowledgeDocumentsCommand(id, body.DocumentIds,
            body.OcrMode, body.KeepProofread), ct));

    [HttpPost("{id:long}/documents/batch-remove")]
    [RequirePermission("ai:knowledge:document:remove")]
    [OperLog("批量删除知识文档", BusinessType.Delete, Action = "批量删除", Target = "知识文档")]
    public async Task<R<AiKnowledgeBatchResultVo>> BatchRemove(long id, [FromBody] AiKnowledgeBatchBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new BatchRemoveAiKnowledgeDocumentsCommand(id, body.DocumentIds), ct));

    [HttpPost("{id:long}/vector-deletes/{deleteId:long}/reset")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("重置向量墓碑死信", BusinessType.Update, Action = "重置死信", Target = "向量墓碑")]
    public async Task<R<bool>> ResetVectorDeleteDeadLetter(long id, long deleteId, CancellationToken ct)
        => R.Ok(await mediator.Send(new ResetAiKnowledgeVectorDeleteDeadLetterCommand(id, deleteId), ct));

    [HttpGet("{id:long}/references")]
    [RequirePermission("ai:knowledge:reference:list")]
    [OperLog("查询知识库引用", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<IReadOnlyList<AiAgentVersionReference>>> References(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeReferencesQuery(id), ct));

    [HttpGet("{id:long}/grants")]
    [RequirePermission("ai:knowledge:permission:set")]
    [OperLog("查询知识库授权", BusinessType.Query, Action = "查询", Target = "知识库授权")]
    public async Task<R<ResourceGrantConfigVo>> Grants(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeGrantsQuery(id), ct));

    [HttpPut("{id:long}/grants")]
    [RequirePermission("ai:knowledge:permission:set")]
    [OperLog("设置知识库授权", BusinessType.Update, Action = "授权", Target = "知识库授权")]
    public async Task<R<long>> SaveGrants(long id, [FromBody] SaveResourceGrantsBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new SaveAiKnowledgeGrantsCommand(id, body), ct));

    [HttpGet("{id:long}/documents/{documentId:long}/chunks")]
    [RequirePermission("ai:knowledge:read")]
    [OperLog("查询知识分段", BusinessType.Query, Action = "查询", Target = "知识分段")]
    public async Task<R<PageResult<AiKnowledgeChunkVo>>> Chunks(long id, long documentId, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, [FromQuery] long? chunkId, [FromQuery] int? pageNumber, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new GetAiKnowledgeDocumentChunksQuery(id, documentId, page, keyword, chunkId, pageNumber), ct));

    [HttpGet("{id:long}/documents/{documentId:long}/content")]
    [ClientAccess("admin,biz", "pc,app")]
    [RequirePermission("ai:knowledge:read")]
    [OperLog("下载知识文档", BusinessType.Export, Action = "下载", Target = "知识文档")]
    public async Task<FileContentResult> Content(long id, long documentId, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new ServiceException("请先登录");
        // 治理端（管理后台）不受"已被已发布智能体引用"约束，超管同样放行；业务端/APP 保留该约束。
        var requirePublishedReference = !currentUser.IsAdmin
            && !string.Equals(currentUser.ClientId, AdminClientId, StringComparison.Ordinal);
        var file = await contentReader.GetForUserAsync(userId, requirePublishedReference, id, documentId, ct);
        if (file is null)
        {
            throw new NotPermissionException("无权读取该知识文档或文档尚未就绪");
        }
        using (file.Content)
        {
            using var buffer = new MemoryStream();
            await file.Content.CopyToAsync(buffer, ct);
            return File(buffer.ToArray(), file.ContentType ?? "application/octet-stream", file.FileName);
        }
    }

    /// <summary>
    /// 召回测试入参校验：库数、问题长度、TopK、重排模型标识与逐库读权限。
    /// 召回测试与导出共用，避免导出端点绕过校验。
    /// </summary>
    private async Task<long[]> ValidatePreviewRequestAsync(AiKnowledgePreviewBo body, CancellationToken ct)
    {
        var knowledgeIds = body.KnowledgeIds.Distinct().ToArray();
        if (knowledgeIds.Length is 0 or > AiKnowledgePreviewDefaults.MaxPreviewTargets)
        {
            throw new ServiceException(
                $"请选择 1-{AiKnowledgePreviewDefaults.MaxPreviewTargets} 个知识库");
        }
        if (string.IsNullOrWhiteSpace(body.Query))
        {
            throw new ServiceException("请输入测试问题");
        }
        if (body.Query.Length > 2000)
        {
            throw new ServiceException("测试问题不能超过 2000 字");
        }
        if (body.TopK is < 1 or > 50)
        {
            throw new ServiceException("TopK 只能为 1-50");
        }
        if (body.RerankModelKey is { Length: > Domain.AiKnowledgeBase.MaxModelKeyLength })
        {
            throw new ServiceException($"重排模型标识不能超过 {Domain.AiKnowledgeBase.MaxModelKeyLength} 个字符");
        }
        foreach (var knowledgeId in knowledgeIds)
        {
            await accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.ReadBit, ct);
        }
        // 查询增强是库级策略：前端隐藏选项不能成为绕过手段，服务端必须拒掉无库开启的请求。
        if (body.EnableQueryExpansion
            && !(await readStore.ListQueryExpansionSettingsAsync(knowledgeIds, ct)).Any(static setting => setting.Enabled))
        {
            throw new ServiceException("所选知识库均未开启查询增强，请关闭该选项");
        }
        return knowledgeIds;
    }

    private FileContentResult ExcelFile(byte[] bytes, string baseName)
        => File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"{exportNaming.Timestamped(baseName)}.xlsx");
}
