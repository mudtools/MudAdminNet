using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Application.OcrProofread;

/// <summary>
/// OCR 校对稿写入编排：草稿按页保存、已核对标记、发布与恢复机器原文。
/// 事务由命令标记 <c>ITransactionalCommand</c> 统一开启，本服务只做校验、合并与落库。
/// </summary>
public sealed class AiKnowledgeProofreadDraftService(
    IAiKnowledgeDocumentStore documentStore,
    IAiKnowledgeOcrSnapshotStore snapshotStore,
    IAiKnowledgeOcrCorrectionStore correctionStore,
    IAiKnowledgeOcrPublishTaskStore publishTaskStore,
    TimeProvider timeProvider,
    IOptions<AiRagOptions> ragOptions)
{
    /// <summary>校对上下文：一次加载好的文档、快照、校对稿与最新任务。</summary>
    public sealed record ProofreadContext(
        AiKnowledgeDocument Document,
        AiKnowledgeOcrSnapshot Snapshot,
        AiKnowledgeOcrCorrection? Correction,
        AiKnowledgeOcrPublishTask? LatestTask,
        IReadOnlyList<AiKnowledgeOcrPageGeometry> Pages,
        IReadOnlyList<AiKnowledgeOcrBaselineGroup> Groups,
        IReadOnlyList<AiKnowledgeOcrSectionProps> Props);

    /// <summary>加载上下文；文档不属于该库、缺快照或源文件已更换时按业务异常拒绝。</summary>
    public async Task<ProofreadContext> LoadAsync(long knowledgeId, long documentId,
        CancellationToken ct = default)
    {
        var document = await documentStore.GetDocumentAsync(documentId, ct)
            ?? throw new ServiceException("文档不存在");
        if (document.KnowledgeId != knowledgeId)
        {
            throw new ServiceException("文档不存在");
        }
        if (document.Status != AiKnowledgeDocumentStatus.Ready)
        {
            throw new ServiceException("文档尚未就绪，不能进行 OCR 校对");
        }
        var snapshot = await snapshotStore.GetSnapshotAsync(documentId, ct)
            ?? throw new ServiceException("机器基线快照缺失，请重新索引文档后再校对");
        if (snapshot.SourceOssId != document.OssId)
        {
            throw new ServiceException("源文件已更换，请重新索引文档后再校对");
        }
        var correction = await correctionStore.GetCorrectionAsync(documentId, ct);
        var latestTask = await publishTaskStore.GetLatestActiveTaskAsync(documentId, ct);
        return new ProofreadContext(
            document,
            snapshot,
            correction,
            latestTask,
            ProofreadJson.DecodePages(snapshot.PagesJson),
            ProofreadJson.DecodeGroups(snapshot.GroupsJson),
            ProofreadJson.DecodeSectionProps(snapshot.SectionPropsJson));
    }

    /// <summary>按页保存草稿：快照换代时先整体合并旧草稿，再应用本页差异。</summary>
    public async Task<AiKnowledgeOcrProofreadSaveResultVo> SavePageAsync(ProofreadContext context, int page,
        int version, IReadOnlyList<ProofreadItemBo> submittedItems, CancellationToken ct = default)
    {
        var (correction, exists) = await EnsureCorrectionAsync(context, version, ct);
        EnsureVersion(correction, version);
        EnsurePageInRange(context, page);
        correction = await MergeToLatestSnapshotAsync(context, correction, ct);

        var normalized = NormalizeItems(context, page, submittedItems);
        var draftPages = ProofreadJson.DecodePayload(correction.DraftJson).ToList();
        var baselineItems = AiKnowledgeOcrProofreadWorkspace.GetBaselineItems(
            context.Groups, page, context.Props);
        if (ItemsEquals(normalized, baselineItems))
        {
            draftPages.RemoveAll(payload => payload.Page == page);
        }
        else
        {
            draftPages.RemoveAll(payload => payload.Page == page);
            draftPages.Add(new AiKnowledgeOcrProofreadPagePayload(page, false, normalized));
        }

        correction.DraftJson = ProofreadJson.EncodePayload(draftPages);
        await correctionStore.SaveCorrectionAsync(correction, exists ? version : null, ct);
        return await CompleteSaveAsync(context, correction, ct);
    }

    /// <summary>标记/取消本页已核对：轻量进度标记，只动 reviewed_pages 与版本号。</summary>
    public async Task<AiKnowledgeOcrProofreadSaveResultVo> MarkReviewedAsync(ProofreadContext context, int page,
        int version, bool reviewed, CancellationToken ct = default)
    {
        var (correction, exists) = await EnsureCorrectionAsync(context, version, ct);
        EnsureVersion(correction, version);
        EnsurePageInRange(context, page);
        var reviewedPages = AiKnowledgeOcrProofreadWorkspace.ParsePages(correction.ReviewedPages).ToList();
        if (reviewed)
        {
            reviewedPages.Add(page);
        }
        else
        {
            reviewedPages.Remove(page);
        }
        correction.ReviewedPages = AiKnowledgeOcrProofreadWorkspace.EncodePages(reviewedPages);
        await correctionStore.SaveCorrectionAsync(correction, exists ? version : null, ct);
        return await CompleteSaveAsync(context, correction, ct);
    }

    /// <summary>放弃未发布草稿：恢复到最近一次已发布载荷或纯机器基线。</summary>
    public async Task<AiKnowledgeOcrProofreadSaveResultVo> DiscardDraftAsync(ProofreadContext context, int version,
        CancellationToken ct = default)
    {
        var correction = context.Correction ?? throw new ServiceException("当前没有校对稿");
        EnsureVersion(correction, version);
        var published = ProofreadJson.DecodePayload(correction.PublishedJson);
        correction.DraftJson = ProofreadJson.EncodePayload(published);
        await correctionStore.SaveCorrectionAsync(correction, version, ct);
        return await CompleteSaveAsync(context, correction, ct);
    }

    /// <summary>发布校对：固化已发布载荷、入队非阻断任务并把文档推进到待同步态。</summary>
    public async Task<AiKnowledgeOcrProofreadPublishVo> PublishAsync(ProofreadContext context, int version,
        CancellationToken ct = default)
    {
        var correction = context.Correction ?? throw new ServiceException("请先保存校对草稿后再发布");
        EnsureVersion(correction, version);
        var published = ProofreadJson.DecodePayload(correction.DraftJson);
        if (published.Count == 0)
        {
            throw new DomainException("没有可发布的人工校对内容");
        }
        var payloadHash = ProofreadJson.ComputePayloadHash(published);
        correction.DraftJson = ProofreadJson.EncodePayload(published);
        correction.PublishedJson = correction.DraftJson;
        correction.PublishedHash = payloadHash;
        // 生效标记必须随发布一起落库：普通重跑靠它判定「已发布载荷可参与合并」，
        // 漏置会让重跑后人工文本被新机器结果整体覆盖。
        correction.IsActive = true;
        await correctionStore.SaveCorrectionAsync(correction, version, ct);

        var task = await CreateTaskAsync(context, correction, AiKnowledgeOcrPublishMode.Correction, payloadHash,
            ct);
        await documentStore.AcceptProofreadPublishAsync(context.Document.Id, true, NowUtc, ct);
        return new AiKnowledgeOcrProofreadPublishVo { TaskId = task.Id, ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Pending };
    }

    /// <summary>恢复机器原文：清空校对生效状态并入队 restore 任务，主索引状态不受影响。</summary>
    public async Task<AiKnowledgeOcrProofreadPublishVo> RestoreMachineAsync(ProofreadContext context, int version,
        CancellationToken ct = default)
    {
        var correction = context.Correction ?? throw new ServiceException("当前没有可恢复的校对稿");
        EnsureVersion(correction, version);
        correction.DraftJson = AiKnowledgeOcrCorrection.EmptyPayload;
        correction.PublishedJson = null;
        correction.PublishedHash = null;
        correction.IsActive = false;
        correction.ReviewedPages = null;
        await correctionStore.SaveCorrectionAsync(correction, version, ct);

        var task = await CreateTaskAsync(context, correction, AiKnowledgeOcrPublishMode.Restore, "none", ct);
        await documentStore.AcceptProofreadPublishAsync(context.Document.Id, false, NowUtc, ct);
        return new AiKnowledgeOcrProofreadPublishVo { TaskId = task.Id, ProofreadSyncStatus = AiKnowledgeProofreadSyncStatus.Pending };
    }

    /// <summary>当前生效低置信阈值，供前端默认标色。</summary>
    public double LowConfidenceThreshold => ragOptions.Value.Ocr.LowConfidenceThreshold;

    private async Task<AiKnowledgeOcrProofreadSaveResultVo> CompleteSaveAsync(ProofreadContext context,
        AiKnowledgeOcrCorrection correction, CancellationToken ct)
    {
        var draftPages = ProofreadJson.DecodePayload(correction.DraftJson);
        var status = ResolveStatus(correction, draftPages.Count);
        await documentStore.SetProofreadStatusAsync(context.Document.Id, status, NowUtc, ct);
        return new AiKnowledgeOcrProofreadSaveResultVo
        {
            Version = correction.Version ?? 1,
            SavedAt = NowUtc,
            ChangedPageCount = draftPages.Count,
            ProofreadStatus = status
        };
    }

    private async Task<(AiKnowledgeOcrCorrection Correction, bool Exists)> EnsureCorrectionAsync(
        ProofreadContext context, int version, CancellationToken ct)
    {
        if (context.Correction is not null)
        {
            return (context.Correction, true);
        }
        if (version < 1)
        {
            throw new ConcurrencyConflictException("校对草稿版本已变化，请刷新后重试", ErrorCodes.ProofreadVersionConflict);
        }
        // 首次保存/标记时创建校对稿；返回 exists=false 让存储走插入分支。
        return (AiKnowledgeOcrCorrection.Create(context.Document.Id, context.Document.KnowledgeId,
            context.Snapshot.Id, context.Snapshot.BaselineHash, context.Snapshot.SourceSha256), false);
    }

    private static void EnsureVersion(AiKnowledgeOcrCorrection correction, int version)
    {
        if ((correction.Version ?? 1) != version)
        {
            throw new ConcurrencyConflictException("校对草稿版本已变化，请刷新后重试", ErrorCodes.ProofreadVersionConflict);
        }
    }

    private static void EnsurePageInRange(ProofreadContext context, int page)
    {
        if (page < 1 || page > context.Pages.Count)
        {
            throw new DomainException($"页码超出文档页数范围（1~{context.Pages.Count}）");
        }
    }

    /// <summary>
    /// 快照换代检测：草稿/已发布载荷整体经三方合并迁到新基线，用户无感知且不丢改动。
    /// 旧基线不可回溯时明确报错，引导放弃草稿后重来，禁止静默丢弃。
    /// </summary>
    private async Task<AiKnowledgeOcrCorrection> MergeToLatestSnapshotAsync(ProofreadContext context,
        AiKnowledgeOcrCorrection correction, CancellationToken ct)
    {
        if (string.Equals(correction.BaselineHash, context.Snapshot.BaselineHash, StringComparison.Ordinal))
        {
            return correction;
        }
        var oldSnapshot = await snapshotStore.GetSnapshotByIdAsync(correction.SnapshotId, ct)
            ?? throw new ServiceException("原基线快照已不可用，请放弃草稿后重新校对");
        correction.DraftJson = ProofreadJson.EncodePayload(ProofreadSnapshotMerger.MergePages(
            oldSnapshot.GroupsJson, context.Groups, ProofreadJson.DecodePayload(correction.DraftJson)));
        var published = ProofreadJson.DecodePayload(correction.PublishedJson);
        if (published.Count > 0)
        {
            var mergedPublished = ProofreadSnapshotMerger.MergePages(oldSnapshot.GroupsJson, context.Groups,
                published);
            correction.PublishedJson = ProofreadJson.EncodePayload(mergedPublished);
            correction.PublishedHash = ProofreadJson.ComputePayloadHash(mergedPublished);
        }
        correction.SnapshotId = context.Snapshot.Id;
        correction.BaselineHash = context.Snapshot.BaselineHash;
        correction.SourceSha256 = context.Snapshot.SourceSha256;
        return correction;
    }

    /// <summary>把前端整页行序列规范化为落库编辑项，并校验归属、长度与坐标。</summary>
    private static IReadOnlyList<AiKnowledgeOcrProofreadItem> NormalizeItems(ProofreadContext context, int page,
        IReadOnlyList<ProofreadItemBo> submittedItems)
    {
        if (submittedItems.Count == 0)
        {
            return [];
        }
        var pageLineIds = AiKnowledgeOcrProofreadWorkspace.GetPageLineIds(context.Groups, page);
        var lockedGroups = AiKnowledgeOcrProofreadWorkspace.GetLockedGroupIndexes(context.Groups, page);
        var geometry = context.Pages.FirstOrDefault(item => item.Page == page);
        var baselineTexts = context.Groups.Where(group => group.Page == page && !group.Locked)
            .SelectMany(group => group.Lines)
            .GroupBy(line => line.LineId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Text, StringComparer.Ordinal);
        var result = new List<AiKnowledgeOcrProofreadItem>(submittedItems.Count);
        for (var index = 0; index < submittedItems.Count; index++)
        {
            result.Add(NormalizeItem(submittedItems[index], index + 1, pageLineIds, lockedGroups, geometry,
                baselineTexts));
        }
        return result;
    }

    private static AiKnowledgeOcrProofreadItem NormalizeItem(ProofreadItemBo item, int sequence,
        HashSet<string> pageLineIds, HashSet<int> lockedGroups, AiKnowledgeOcrPageGeometry? geometry,
        IReadOnlyDictionary<string, string> baselineTexts)
    {
        if (string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                StringComparison.Ordinal))
        {
            var lockedGroupIndex = AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(item.OriginGroupKey);
            if (lockedGroupIndex is null || !lockedGroups.Contains(lockedGroupIndex.Value))
            {
                throw new DomainException($"第 {sequence} 项锁定块归属不存在的基线组");
            }
            return new AiKnowledgeOcrProofreadItem(
                AiKnowledgeOcrProofreadShape.LockedSectionItemType,
                AiKnowledgeOcrBaselineBuilder.GroupKey(lockedGroupIndex.Value),
                [], string.Empty, null, null, null, null, null,
                AiKnowledgeOcrProofreadShape.OriginBaseline, false, false, null, false);
        }
        if (!string.Equals(item.ItemType, AiKnowledgeOcrProofreadShape.LineItemType, StringComparison.Ordinal))
        {
            throw new DomainException($"第 {sequence} 项类型未知：{item.ItemType}");
        }

        var text = (item.Text ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            throw new DomainException($"第 {sequence} 行文本不能为空");
        }
        if (text.Length > AiKnowledgeOcrProofreadShape.MaxLineTextLength)
        {
            throw new DomainException(
                $"第 {sequence} 行文本不能超过 {AiKnowledgeOcrProofreadShape.MaxLineTextLength} 个字符");
        }
        if (item.OriginLineIds.Count > AiKnowledgeOcrProofreadShape.MaxOriginLineIdsPerItem)
        {
            throw new DomainException(
                $"第 {sequence} 行归并的基线行数不能超过 {AiKnowledgeOcrProofreadShape.MaxOriginLineIdsPerItem}");
        }
        foreach (var lineId in item.OriginLineIds)
        {
            if (!pageLineIds.Contains(lineId))
            {
                throw new DomainException($"第 {sequence} 行包含不属于当前页的基线行标识");
            }
        }

        var box = ResolveBox(item, sequence, geometry);
        // 机器未改行交由新基线自然重放：只有人工改过文本或纯补录才标记 modified。
        var untouched = item.OriginLineIds.Count == 1
            && baselineTexts.TryGetValue(item.OriginLineIds[0], out var baselineText)
            && string.Equals(text, baselineText, StringComparison.Ordinal);
        var origin = item.OriginLineIds.Count == 0
            ? AiKnowledgeOcrProofreadShape.OriginManual
            : AiKnowledgeOcrProofreadShape.OriginBaseline;
        var groupKey = AiKnowledgeOcrBaselineBuilder.TryParseGroupKey(item.OriginLineIds.Count > 0
            ? item.OriginLineIds[0]
            : item.OriginGroupKey) is int groupIndex
            ? AiKnowledgeOcrBaselineBuilder.GroupKey(groupIndex)
            : item.OriginGroupKey;
        return new AiKnowledgeOcrProofreadItem(
            AiKnowledgeOcrProofreadShape.LineItemType,
            groupKey,
            item.OriginLineIds,
            text,
            box.Left,
            box.Top,
            box.Right,
            box.Bottom,
            item.Score,
            origin,
            !untouched,
            false,
            null,
            false);
    }

    private static (double? Left, double? Top, double? Right, double? Bottom) ResolveBox(ProofreadItemBo item,
        int sequence, AiKnowledgeOcrPageGeometry? geometry)
    {
        var hasAny = item.Left is not null || item.Top is not null || item.Right is not null || item.Bottom is not null;
        if (!hasAny)
        {
            return (null, null, null, null);
        }
        if (item.Left is null || item.Top is null || item.Right is null || item.Bottom is null)
        {
            throw new DomainException($"第 {sequence} 行框坐标不完整");
        }
        if (item.Left >= item.Right || item.Top >= item.Bottom)
        {
            throw new DomainException($"第 {sequence} 行框坐标宽高必须为正");
        }
        if (geometry is { Width: > 0, Height: > 0 }
            && (item.Left < 0 || item.Top < 0 || item.Right > geometry.Width || item.Bottom > geometry.Height))
        {
            throw new DomainException($"第 {sequence} 行框坐标超出页面范围");
        }
        return (item.Left, item.Top, item.Right, item.Bottom);
    }

    /// <summary>比对提交行与基线行是否完全一致；一致则从稀疏草稿移除该页。</summary>
    private static bool ItemsEquals(IReadOnlyList<AiKnowledgeOcrProofreadItem> submitted,
        IReadOnlyList<AiKnowledgeOcrProofreadItem> baseline)
    {
        if (submitted.Count != baseline.Count)
        {
            return false;
        }
        for (var index = 0; index < submitted.Count; index++)
        {
            var actual = submitted[index];
            var expected = baseline[index];
            if (!string.Equals(actual.ItemType, expected.ItemType, StringComparison.Ordinal)
                || !string.Equals(actual.OriginGroupKey, expected.OriginGroupKey, StringComparison.Ordinal)
                || !actual.OriginLineIds.SequenceEqual(expected.OriginLineIds, StringComparer.Ordinal)
                || !string.Equals(actual.Text, expected.Text, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static string ResolveStatus(AiKnowledgeOcrCorrection correction, int draftPageCount)
        => draftPageCount > 0
            ? AiKnowledgeProofreadStatus.Draft
            : correction.IsActive
                ? AiKnowledgeProofreadStatus.Active
                : AiKnowledgeProofreadStatus.None;

    private async Task<AiKnowledgeOcrPublishTask> CreateTaskAsync(ProofreadContext context,
        AiKnowledgeOcrCorrection correction, string mode, string payloadHash, CancellationToken ct)
    {
        var task = AiKnowledgeOcrPublishTask.Create(
            context.Document.Id,
            context.Document.KnowledgeId,
            correction.Id,
            correction.Version ?? 1,
            mode,
            payloadHash,
            context.Document.IndexGeneration + 1,
            context.Snapshot.SourceSha256,
            context.Document.PublishedTargetId);
        await publishTaskStore.SaveTaskAsync(task, null, ct);
        await publishTaskStore.SupersedePendingTasksAsync(context.Document.Id, task.Id, ct);
        return task;
    }

    private DateTime NowUtc => timeProvider.GetUtcNow().UtcDateTime;
}
