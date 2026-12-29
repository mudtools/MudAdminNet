import type { ID, PageQuery, PageResult } from '@/api/common';
import type {
  ResourceGrantConfig,
  SaveResourceGrantsPayload,
} from '@/api/security/resource-grant';

import type {
  AiAgentVersionReference,
  AiKnowledge,
  AiKnowledgeBatchResult,
  AiKnowledgeChunk,
  AiKnowledgeChunkPipeline,
  AiKnowledgeChunkPipelinePayload,
  AiKnowledgeCompileArtifactsVo,
  AiKnowledgeCompileEnqueueResult,
  AiKnowledgeCompileHealthVo,
  AiKnowledgeCompileSettingsUpdatePayload,
  AiKnowledgeCompileSettingsVo,
  AiKnowledgeDocument,
  AiKnowledgeDocumentStatus,
  AiKnowledgeEmbeddingModelOption,
  AiKnowledgeGraphSummaryVo,
  AiKnowledgeLimits,
  AiKnowledgeManualBoundariesPayload,
  AiKnowledgeOcrMode,
  AiKnowledgeOpsDocument,
  AiKnowledgeOpsStatus,
  AiKnowledgeOpsSummary,
  AiKnowledgePayload,
  AiKnowledgePipelineBindingPayload,
  AiKnowledgePreviewPayload,
  AiKnowledgePreviewResult,
  AiKnowledgePreviewTarget,
  AiKnowledgeProofreadItem,
  AiKnowledgeProofreadPublishResult,
  AiKnowledgeProofreadSaveResult,
  AiKnowledgeProofreadStatusResult,
  AiKnowledgeProofreadVersionPayload,
  AiKnowledgeProofreadWorkspace,
  AiKnowledgeRerankModelOption,
  AiKnowledgeUpdatePayload,
  AiKnowledgeVectorDelete,
  AiKnowledgeVectorSyncStatus,
  AiKnowledgeVisionModelOption,
  AiKnowledgeWorkspace,
  SaveAiKnowledgeProofreadPagePayload,
} from './model';

import { ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  root = '/ai/knowledge',
}

export function aiKnowledgeList(params?: PageQuery) {
  return runtime.http.get<PageResult<AiKnowledge>>(`${Api.root}/list`, {
    params,
  });
}

export function aiKnowledgeEmbeddingModels() {
  return runtime.http.get<AiKnowledgeEmbeddingModelOption[]>(
    `${Api.root}/embedding-models`,
  );
}

/** 库内问答 / 召回测试可选的重排模型（仅 Rerank 类型） */
export function aiKnowledgeRerankModels() {
  return runtime.http.get<AiKnowledgeRerankModelOption[]>(
    `${Api.root}/rerank-models`,
  );
}

/** Vision 档可选的视觉模型（聊天类型且声明支持视觉输入） */
export function aiKnowledgeVisionModels() {
  return runtime.http.get<AiKnowledgeVisionModelOption[]>(
    `${Api.root}/vision-models`,
  );
}

export function aiKnowledgeAdd(data: AiKnowledgePayload) {
  return runtime.http.postWithMsg<ID>(Api.root, data);
}

export function aiKnowledgeUpdate(data: AiKnowledgeUpdatePayload) {
  return runtime.http.putWithMsg<ID>(Api.root, data);
}

export function aiKnowledgeChangeStatus(
  id: ID,
  enabled: boolean,
  version: number,
) {
  return runtime.http.putWithMsg<ID>(`${Api.root}/${id}/status`, {
    enabled,
    version,
  });
}

export function aiKnowledgeRemove(id: ID, version: number) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${id}`, {
    params: { version },
  });
}

export function aiKnowledgeDocuments(
  id: ID,
  params?: PageQuery & {
    keyword?: string;
    onlyFailed?: boolean;
    status?: AiKnowledgeDocumentStatus;
    vectorSyncStatus?: AiKnowledgeVectorSyncStatus;
  },
) {
  return runtime.http.get<PageResult<AiKnowledgeDocument>>(
    `${Api.root}/${id}/documents`,
    { params },
  );
}

/** 知识库文档清单导出：与列表同一组筛选条件，服务端单次上限 10000 行 */
export function aiKnowledgeDocumentExport(
  id: ID,
  params?: {
    keyword?: string;
    onlyFailed?: boolean;
    status?: AiKnowledgeDocumentStatus;
    vectorSyncStatus?: AiKnowledgeVectorSyncStatus;
  },
) {
  return runtime.http.get<Blob>(`${Api.root}/${id}/documents/export`, {
    isTransformResponse: false,
    params,
    responseType: 'blob',
    timeout: 60 * 1000,
  });
}

/** 文档工作台摘要：四类计数与能力位，供首屏与轮询使用 */
export function aiKnowledgeWorkspace(id: ID) {
  return runtime.http.get<AiKnowledgeWorkspace | null>(
    `${Api.root}/${id}/workspace`,
  );
}

/** 批量重新索引：部分成功语义，返回逐条失败原因；ocrMode 留空取库级默认档位 */
export function aiKnowledgeBatchReprocess(
  id: ID,
  documentIds: ID[],
  ocrMode?: AiKnowledgeOcrMode,
) {
  return runtime.http.postWithMsg<AiKnowledgeBatchResult>(
    `${Api.root}/${id}/documents/batch-reprocess`,
    { documentIds, ocrMode },
  );
}

/** 批量删除：部分成功语义，返回逐条失败原因 */
export function aiKnowledgeBatchRemove(id: ID, documentIds: ID[]) {
  return runtime.http.postWithMsg<AiKnowledgeBatchResult>(
    `${Api.root}/${id}/documents/batch-remove`,
    { documentIds },
  );
}

export function aiKnowledgeUpload(
  id: ID,
  file: Blob,
  ocrMode?: AiKnowledgeOcrMode,
  onProgress?: (percent: number) => void,
) {
  const formData = new FormData();
  formData.append('file', file);
  return runtime.http.postWithMsg<AiKnowledgeDocument>(
    `${Api.root}/${id}/documents`,
    formData,
    {
      headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
      // 底层 axios 适配器支持进度回调；不支持时只是不更新百分比
      onUploadProgress: onProgress
        ? (event: { loaded: number; total?: number }) => {
            if (event.total && event.total > 0) {
              onProgress(
                Math.min(100, Math.round((event.loaded / event.total) * 100)),
              );
            }
          }
        : undefined,
      params: ocrMode ? { ocrMode } : undefined,
      timeout: 5 * 60 * 1000,
    },
  );
}

export function aiKnowledgeReprocess(
  id: ID,
  documentId: ID,
  ocrMode?: AiKnowledgeOcrMode,
  keepProofread?: boolean,
) {
  return runtime.http.postWithMsg<void>(
    `${Api.root}/${id}/documents/${documentId}/reprocess`,
    { keepProofread, ocrMode },
  );
}

/** 取消索引：处理中只打取消标志（派生为「取消中」），待处理直接转已取消；可再重新索引 */
export function aiKnowledgeCancelIndex(id: ID, documentId: ID) {
  return runtime.http.postWithMsg<boolean>(
    `${Api.root}/${id}/documents/${documentId}/cancel`,
  );
}

/**
 * 库级编译设置：图谱/本体/事实断言（Claims）编译开关的有效值（null 覆盖已解析为全局默认）。
 * 变更任一开关会触发整库重新编译，调用方需提示用户。
 */
export function aiKnowledgeCompileSettings(id: ID) {
  return runtime.http.get<AiKnowledgeCompileSettingsVo>(
    `${Api.root}/${id}/compile/settings`,
  );
}

/** 修改库级编译设置；graphEnabled/ontologyEnabled/claimsEnabled 传 null 表示清除库级覆盖 */
export function aiKnowledgeUpdateCompileSettings(
  id: ID,
  payload: AiKnowledgeCompileSettingsUpdatePayload,
) {
  return runtime.http.putWithMsg<AiKnowledgeCompileSettingsVo>(
    `${Api.root}/${id}/compile/settings`,
    payload,
  );
}

/** 图谱摘要：实体/关系/断言规模与抽取降级文档数，只读 */
export function aiKnowledgeGraphSummary(id: ID) {
  return runtime.http.get<AiKnowledgeGraphSummaryVo>(
    `${Api.root}/${id}/graph/summary`,
  );
}

/** 编译产物：单篇文档的结构树 / 页索引 / Wiki 词条聚合，供下钻核验，只读 */
export function aiKnowledgeCompileArtifacts(id: ID, documentId: ID) {
  return runtime.http.get<AiKnowledgeCompileArtifactsVo>(
    `${Api.root}/${id}/documents/${documentId}/compile/artifacts`,
  );
}

/** 编译健康：库级汇总计数与逐文档编译状态（可按文档过滤），只读 */
export function aiKnowledgeCompileHealth(id: ID, documentId?: ID) {
  return runtime.http.get<AiKnowledgeCompileHealthVo>(
    `${Api.root}/${id}/compile/health`,
    { params: documentId ? { documentId } : undefined },
  );
}

/**
 * 重新编译单篇文档：force 为 true 时忽略 digest 复用，立即入队；
 * 端点无请求体，force 走查询参数。返回是否被接受与当前状态。
 * 默认 force=false：内容未变化时复用本代产物，避免重复调用模型。
 */
export function aiKnowledgeRecompileDocument(
  id: ID,
  documentId: ID,
  force = false,
) {
  return runtime.http.postWithMsg<AiKnowledgeCompileEnqueueResult>(
    `${Api.root}/${id}/documents/${documentId}/recompile`,
    {},
    { params: { force } },
  );
}

/** 整库重新编译：口径与单篇一致，documentId 为空表示全部就绪文档；默认跳过内容未变的文档 */
export function aiKnowledgeRecompile(id: ID, force = false) {
  return runtime.http.postWithMsg<AiKnowledgeCompileEnqueueResult>(
    `${Api.root}/${id}/recompile`,
    {},
    { params: { force } },
  );
}

/** 分段查看：按文档分页列出分段（关键词过滤 + 排序白名单），响应不含向量本体 */
export function aiKnowledgeChunks(
  id: ID,
  documentId: ID,
  params?: PageQuery & {
    chunkId?: ID;
    keyword?: string;
    pageNumber?: number;
  },
) {
  return runtime.http.get<PageResult<AiKnowledgeChunk>>(
    `${Api.root}/${id}/documents/${documentId}/chunks`,
    { params },
  );
}

export function aiKnowledgeRemoveDocument(id: ID, documentId: ID) {
  return runtime.http.deleteWithMsg<void>(
    `${Api.root}/${id}/documents/${documentId}`,
  );
}

export function aiKnowledgeReferences(id: ID) {
  return runtime.http.get<AiAgentVersionReference[]>(
    `${Api.root}/${id}/references`,
  );
}

export function aiKnowledgeGrants(id: ID) {
  return runtime.http.get<ResourceGrantConfig>(`${Api.root}/${id}/grants`);
}

export function aiKnowledgeSaveGrants(
  id: ID,
  payload: SaveResourceGrantsPayload,
) {
  return runtime.http.putWithMsg<number>(`${Api.root}/${id}/grants`, payload);
}

export function aiKnowledgeDownload(id: ID, documentId: ID) {
  return runtime.http.get<Blob>(
    `${Api.root}/${id}/documents/${documentId}/content`,
    {
      isTransformResponse: false,
      responseType: 'blob',
      timeout: 5 * 60 * 1000,
    },
  );
}

/** 召回测试库选择器：ReadBit 可见库清单（含就绪数/停用/模型状态） */
export function aiKnowledgePreviewTargets() {
  return runtime.http.get<AiKnowledgePreviewTarget[]>(
    `${Api.root}/preview/targets`,
  );
}

/** 跨库文档队列：可见性下推 + 固定更新时间倒序 + 行级能力位 */
export function aiKnowledgeOpsDocuments(
  params?: PageQuery & {
    keyword?: string;
    knowledgeId?: ID;
    ocrFailureKind?: string;
    ocrMode?: AiKnowledgeOcrMode;
    onlyFailed?: boolean;
    onlyUnreadable?: boolean;
    status?: AiKnowledgeDocumentStatus;
    vectorSyncStatus?: AiKnowledgeVectorSyncStatus;
  },
) {
  return runtime.http.get<PageResult<AiKnowledgeOpsDocument>>(
    `${Api.root}/ops/documents`,
    { params },
  );
}

/** 跨库文档队列顶部计数：只统计当前用户可见的知识库范围 */
export function aiKnowledgeOpsSummary() {
  return runtime.http.get<AiKnowledgeOpsSummary>(`${Api.root}/ops/summary`);
}

/** 运行期诊断：配置快照 + OCR 引擎可用性 + 向量存储健康 */
export function aiKnowledgeOpsStatus() {
  return runtime.http.get<AiKnowledgeOpsStatus>(`${Api.root}/ops/status`);
}

/** 跨库批量重新索引：按库分组复用单库批量命令，部分成功语义 */
export function aiKnowledgeCrossBatchReprocess(
  documentIds: ID[],
  ocrMode?: AiKnowledgeOcrMode,
) {
  return runtime.http.postWithMsg<AiKnowledgeBatchResult>(
    `${Api.root}/ops/documents/batch-reprocess`,
    { documentIds, ocrMode },
  );
}

/** 跨库批量删除：按所属知识库分组复用单库批量删除，部分成功语义 */
export function aiKnowledgeCrossBatchRemove(documentIds: ID[]) {
  return runtime.http.postWithMsg<AiKnowledgeBatchResult>(
    `${Api.root}/ops/documents/batch-remove`,
    { documentIds },
  );
}

/** 全量重建索引：可见范围内全部文档回到待索引（digest 升版/分块模型升级后的强制重建入口） */
export function aiKnowledgeRebuildAllIndexes(ocrMode?: AiKnowledgeOcrMode) {
  return runtime.http.postWithMsg<AiKnowledgeBatchResult>(
    `${Api.root}/ops/rebuild-all-indexes`,
    { ocrMode },
  );
}

/** 向量删除死信分页（Tab 2）：可见性 ReadBit 下推、行级重置能力位 EditBit */
export function aiKnowledgeOpsVectorDeletes(
  params?: PageQuery & {
    keyword?: string;
    knowledgeId?: ID;
  },
) {
  return runtime.http.get<PageResult<AiKnowledgeVectorDelete>>(
    `${Api.root}/ops/vector-deletes`,
    { params },
  );
}

/** 重置向量墓碑死信：状态回 Pending，下一轮扫描可重试 */
export function aiKnowledgeResetVectorDelete(knowledgeId: ID, deleteId: ID) {
  return runtime.http.postWithMsg<boolean>(
    `${Api.root}/${knowledgeId}/vector-deletes/${deleteId}/reset`,
  );
}

export function aiKnowledgePreview(payload: AiKnowledgePreviewPayload) {
  return runtime.http.post<AiKnowledgePreviewResult>(
    `${Api.root}/preview`,
    payload,
    { timeout: 60 * 1000 },
  );
}

/** 导出单库召回测试结果：入参口径与 preview 一致，返回 xlsx 流 */
export function aiKnowledgePreviewExport(
  id: ID,
  payload: AiKnowledgePreviewPayload,
) {
  return runtime.http.post<Blob>(`${Api.root}/${id}/preview/export`, payload, {
    isTransformResponse: false,
    responseType: 'blob',
    timeout: 60 * 1000,
  });
}

/** 导出多库召回测试结果：xlsx 含知识库列，口径与单库导出一致 */
export function aiKnowledgePreviewExportMulti(
  payload: AiKnowledgePreviewPayload,
) {
  return runtime.http.post<Blob>(`${Api.root}/preview/export`, payload, {
    isTransformResponse: false,
    responseType: 'blob',
    timeout: 60 * 1000,
  });
}

export function aiKnowledgeLimits() {
  return runtime.http.get<AiKnowledgeLimits>(`${Api.root}/limits`);
}

// —— OCR 人工校对（PRD-35）——

/**
 * 加载指定页工作区；不传 page 时后端落在首个低置信/不可读页。
 * 页面图在此一次性取回，避免仅第一次进页时出现短暂破图。
 */
export async function aiKnowledgeProofreadWorkspace(
  id: ID,
  documentId: ID,
  page?: number,
) {
  const workspace = await runtime.http.get<AiKnowledgeProofreadWorkspace>(
    `${Api.root}/${id}/documents/${documentId}/proofread`,
    { params: page ? { page } : undefined },
  );
  try {
    const image = await aiKnowledgeProofreadPageImage(
      id,
      documentId,
      workspace.currentPage,
    );
    return { image, workspace };
  } catch {
    // 页面图失败不阻断文本编辑：画布回退无底图，错误在画布内提示
    return { image: null, workspace };
  }
}

/** 保存载荷只提交契约字段（版本 + 页内行），剥离前端展示态 */
export function toProofreadSavePayload(
  version: number,
  items: AiKnowledgeProofreadItem[],
): SaveAiKnowledgeProofreadPagePayload {
  return {
    items: items.map((item) => ({
      bottom: item.bottom ?? null,
      convertibleTable: false,
      itemType: item.itemType,
      left: item.left ?? null,
      lockedKind: item.lockedKind ?? null,
      modified: item.modified,
      needsReview: item.needsReview,
      origin: item.origin,
      originGroupKey: item.originGroupKey ?? null,
      originLineIds: [...item.originLineIds],
      right: item.right ?? null,
      score: item.score ?? null,
      tableLines: null,
      text: item.text,
      top: item.top ?? null,
    })),
    version,
  };
}

/** 保存单页草稿（稀疏差异），返回更新后的版本号 */
export async function aiKnowledgeProofreadSavePage(
  id: ID,
  documentId: ID,
  page: number,
  payload: SaveAiKnowledgeProofreadPagePayload,
) {
  return runtime.http.put<AiKnowledgeProofreadSaveResult>(
    `${Api.root}/${id}/documents/${documentId}/proofread/pages/${page}`,
    { items: payload.items, version: payload.version },
  );
}

/** 发布增量：当前用户改动落成人工修正记录并重建分段，返回发布与同步状态 */
export async function aiKnowledgeProofreadPublish(
  id: ID,
  documentId: ID,
  version: number,
) {
  return runtime.http.post<AiKnowledgeProofreadPublishResult>(
    `${Api.root}/${id}/documents/${documentId}/proofread/publish`,
    { version } satisfies AiKnowledgeProofreadVersionPayload,
  );
}

/** 丢弃全部草稿改动（已生效修正保留） */
export async function aiKnowledgeProofreadDiscardDraft(
  id: ID,
  documentId: ID,
  version: number,
) {
  return runtime.http.post<AiKnowledgeProofreadSaveResult>(
    `${Api.root}/${id}/documents/${documentId}/proofread/discard-draft`,
    { version } satisfies AiKnowledgeProofreadVersionPayload,
  );
}

/** 恢复机器文本：先丢弃草稿，再停用当前生效的人工修正记录 */
export async function aiKnowledgeProofreadRestoreMachine(
  id: ID,
  documentId: ID,
  version: number,
) {
  return runtime.http.post<AiKnowledgeProofreadPublishResult>(
    `${Api.root}/${id}/documents/${documentId}/proofread/restore-machine`,
    { version } satisfies AiKnowledgeProofreadVersionPayload,
  );
}

/** 标记「低置信已确认」：不改文本、不留修改痕迹，后续重跑/重建不再重复提示 */
export async function aiKnowledgeProofreadMarkReviewed(
  id: ID,
  documentId: ID,
  page: number,
  reviewed: boolean,
  version: number,
) {
  return runtime.http.put<AiKnowledgeProofreadSaveResult>(
    `${Api.root}/${id}/documents/${documentId}/proofread/pages/${page}/reviewed`,
    { reviewed, version },
  );
}

/** 校对状态总览：供抽屉头部展示生效/草稿/同步三态 */
export async function aiKnowledgeProofreadStatus(id: ID, documentId: ID) {
  return runtime.http.get<AiKnowledgeProofreadStatusResult>(
    `${Api.root}/${id}/documents/${documentId}/proofread/status`,
  );
}

/** 页图 JPEG：必须 blob 直取，避免 base64 中转撑爆响应体 */
export function aiKnowledgeProofreadPageImage(
  id: ID,
  documentId: ID,
  page?: number,
) {
  return runtime.http.get<Blob>(
    `${Api.root}/${id}/documents/${documentId}/proofread/pages/${page ?? 1}/image`,
    { isTransformResponse: false, responseType: 'blob' },
  );
}

// —— 切块管线（FR-KB-03）——

/** 库内切块管线版本列表：仅管理位可见，供绑定选择器与版本历史 */
export function aiKnowledgePipelines(id: ID) {
  return runtime.http.get<AiKnowledgeChunkPipeline[]>(
    `${Api.root}/${id}/pipelines`,
  );
}

/** 新建切块管线版本；template/dsl 载荷互斥由服务端静态校验；成功提示由弹窗按业务文案给出 */
export function aiKnowledgeCreatePipeline(
  id: ID,
  payload: AiKnowledgeChunkPipelinePayload,
) {
  return runtime.http.post<AiKnowledgeChunkPipeline>(
    `${Api.root}/${id}/pipelines`,
    payload,
  );
}

/** 绑定/解绑库级生效管线；pipelineVersionId 为空表示解绑并回到库级字段 */
export function aiKnowledgeBindPipeline(
  id: ID,
  payload: AiKnowledgePipelineBindingPayload,
) {
  return runtime.http.putWithMsg<boolean>(
    `${Api.root}/${id}/pipeline-binding`,
    payload,
  );
}

/** 删除库内未绑定的切块管线版本；生效中的版本由服务端拒绝并提示先解绑 */
export function aiKnowledgeDeletePipeline(id: ID, pipelineVersionId: ID) {
  return runtime.http.deleteWithMsg<boolean>(
    `${Api.root}/${id}/pipelines/${pipelineVersionId}`,
  );
}

/**
 * 提交人工切块边界（manual 预设）：结构在提交期预检，坐标越界/重叠在索引期复验。
 * boundariesJson 传空串表示清除人工边界并回到自动策略。
 */
export function aiKnowledgeReplaceManualBoundaries(
  id: ID,
  documentId: ID,
  payload: AiKnowledgeManualBoundariesPayload,
) {
  return runtime.http.putWithMsg<boolean>(
    `${Api.root}/${id}/documents/${documentId}/manual-boundaries`,
    payload,
  );
}
