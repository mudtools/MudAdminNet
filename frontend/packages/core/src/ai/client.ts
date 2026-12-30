import type {
  AiChatCompactionItem,
  AiChatId,
  AiChatRunControlAck,
  AiChatRunSnapshot,
  AiChatRunStopMode,
  AiContextUsage,
  AiFeedbackOverview,
  AiFeedbackQueryFilter,
  AiFeedbackRecordItem,
  AiMyQuotaVo,
  AiOrchestrationPendingSnapshot,
  AiOrchestrationResumeResult,
  AiPageResult,
  AiPushPreemptRequest,
  AiPushStopRequest,
  AiPushTurnId,
  AiPushTurnSignalResult,
  AiPushTurnStateDto,
  AiRuntimeInfo,
  AiSessionSummaryItem,
  AiSessionTurnsResult,
  AiToolActionResult,
  AiTurnFeedback,
  AiUploadResult,
  AiWorkflowRunSummary,
  SetAiTurnFeedbackRequest,
} from '@mud/contracts/ai';

import type { AiDocumentGeneratePayload } from '../api/document';

import { createDocumentApi } from '../api/document';

/**
 * AI 对话 HTTP 客户端（`@mud/core/ai`）：
 * 只依赖注入进来的 http 适配器，三端各自传 `runtime.http`（或移动端封装），
 * 避免共享包直接引用某个应用的运行时实例。
 *
 * 返回值用 `PromiseLike`：各端 http 实现（alova / fetch）返回的都是 thenable，
 * 统一由本层 `await` 收敛成 Promise，调用方只需 `await`。
 */
export interface AiHttp {
  get<T>(url: string, config?: Record<string, unknown>): PromiseLike<T>;
  post<T>(
    url: string,
    data?: unknown,
    config?: Record<string, unknown>,
  ): PromiseLike<T>;
  put<T>(
    url: string,
    data?: unknown,
    config?: Record<string, unknown>,
  ): PromiseLike<T>;
  delete<T>(url: string, config?: Record<string, unknown>): PromiseLike<T>;
}

/** 上传进度回调（0-100；弱网时用于展示进度，实现方可不调用） */
export type AiUploadProgress = (percent: number) => void;

/** 上传适配器：默认走 `/ai/attachment`，各端可注入自己的实现（如原生选择器）。 */
export interface AiUploader {
  (file: File, onProgress?: AiUploadProgress): Promise<AiUploadResult>;
}

/** 上传进度事件（axios/alova 的 onUploadProgress 载荷，只取用到的字段） */
interface UploadProgressEvent {
  loaded: number;
  total?: number;
}

export enum AiApiPath {
  Attachment = '/ai/attachment',
  /** AI 对话非流式入口；运行态控制子路径共用该前缀 */
  Chat = '/ai/chat',
  Config = '/ai/config',
  Consent = '/ai/consent',
  /** 管理端回答反馈分析（ai:usage:list） */
  FeedbackList = '/ai/feedback/list',
  FeedbackOverview = '/ai/feedback/overview',
  /** 编排运行时间线、挂起快照、显式恢复与 Push 运行态（纠偏 / 分级停止 / 状态查询） */
  OrchestrationRuns = '/ai/orchestration/runs',
  Preference = '/ai/preference',
  /** 我的额度：当前会话绑定模型下的生效上限与今日已用量 */
  QuotaMy = '/ai/quota/my',
  Session = '/ai/session',
  /** 提议 + 确认：工具动作确认/取消 */
  ToolAction = '/ai/tool/action',
}

/** 单条助手回答反馈的写入路径（会话归属校验在服务端）。 */
export function aiTurnFeedbackPath(sessionId: string, seq: number): string {
  return `${AiApiPath.Session}/${encodeURIComponent(sessionId)}/turns/${seq}/feedback`;
}

/**
 * Push 运行端点子路径：runId 是雪花 ID，统一字符串化并编码，避免前端精度丢失。
 * action 为 preempt / stop / state，与后端 `/ai/orchestration/runs/{runId}` 组一一对应。
 */
export function aiPushRunPath(
  runId: AiPushTurnId,
  action: 'preempt' | 'state' | 'stop',
): string {
  return `${AiApiPath.OrchestrationRuns}/${encodeURIComponent(String(runId))}/${action}`;
}

/**
 * 交互对话运行态控制路径：`/ai/chat/{runId}/stop` 与 `/input`。
 * runId 为雪花 ID，统一字符串化并编码，避免前端精度丢失。
 */
export function aiChatRunControlPath(
  runId: AiChatId,
  action: 'input' | 'stop',
): string {
  return `${AiApiPath.Chat}/${encodeURIComponent(String(runId))}/${action}`;
}

/** 交互运行快照查询：`/ai/chat/runs/{runId}`（断线重连 / 刷新归位）。 */
export function aiChatRunStatePath(runId: AiChatId): string {
  return `${AiApiPath.Chat}/runs/${encodeURIComponent(String(runId))}`;
}

export interface AiApi {
  config(): Promise<AiRuntimeInfo>;
  /** 上下文用量；会话不存在/越权返回 null。 */
  contextUsage(sessionId: string): Promise<AiContextUsage | null>;
  /** 压缩记录（新的在前）；会话不存在/越权返回空数组。 */
  compactions(
    sessionId: string,
    limit?: number,
  ): Promise<AiChatCompactionItem[]>;
  deleteSession(sessionId: string): Promise<boolean>;
  grantConsent(): Promise<void>;
  /** 保存为文档（受控生成）：返回新文档 id，权限沿用 document:document:upload。 */
  generateDocument(payload: AiDocumentGeneratePayload): Promise<number>;
  /** 确认 AI 提案：返回执行结果（文档提案的 billCode 为文档 id）；已处理/过期/越权会报可读错误。 */
  confirmToolAction(actionId: AiChatId): Promise<AiToolActionResult>;
  /** 取消文档提案：仅 Pending 可取消，已取消视为成功。 */
  cancelToolAction(actionId: AiChatId): Promise<boolean>;
  /** 会话维度编排运行列表（sessionId 为空返回空列表）。 */
  listOrchestrationRuns(
    sessionId: string,
    limit?: number,
  ): Promise<AiWorkflowRunSummary[]>;
  /** 按 runId 拉取挂起快照（断线重连）；非挂起态返回 null。 */
  orchestrationPending(
    runId: number | string,
  ): Promise<AiOrchestrationPendingSnapshot | null>;
  /** 恢复挂起运行：CAS + 租约单飞推进一次。 */
  resumeOrchestration(
    runId: number | string,
    runKey: string,
    payload: Record<string, unknown>,
  ): Promise<AiOrchestrationResumeResult>;
  listSessions(
    pageNum?: number,
    pageSize?: number,
  ): Promise<AiPageResult<AiSessionSummaryItem>>;
  /** 我的额度（权限 ai:chat:use；modelKey 为当前会话绑定模型） */
  myQuota(modelKey: string): Promise<AiMyQuotaVo>;
  revokeConsent(): Promise<void>;
  /** Push 运行态查询（断线重连 / 刷新归位用）；运行不存在返回 null。 */
  pushState(runId: AiPushTurnId): Promise<AiPushTurnStateDto | null>;
  /** 运行中纠偏：安全边界注入并续跑；applied=false 时 errorCode 说明原因。 */
  pushPreempt(
    runId: AiPushTurnId,
    payload: AiPushPreemptRequest,
  ): Promise<AiPushTurnSignalResult>;
  /** 分级停止：graceful 停在安全边界并保留部分产物；immediate 尽快中断在途调用。 */
  pushStop(
    runId: AiPushTurnId,
    payload: AiPushStopRequest,
  ): Promise<AiPushTurnSignalResult>;
  /**
   * 交互运行快照（GET /ai/chat/runs/{runId}）：断线重连/刷新归位；不存在或越权返回 null。
   * 注意与 orchestration 的 `/runs/{runId}` 区分：交互运行以 SSE `run` 帧为准，不混用 pushRunId。
   */
  chatRunState(runId: number | string): Promise<AiChatRunSnapshot | null>;
  /**
   * 分级停止交互运行：graceful 等下一模型步安全边界收口；immediate 立即中断在途调用。
   * applied=false 时按 ack.errorCode 分流（run_not_active/conflict/invalid_mode）。
   */
  stopChat(
    runId: number | string,
    mode: AiChatRunStopMode | null | undefined,
  ): Promise<AiChatRunControlAck>;
  /** 追加输入：仅运行中入队成功（applied=true）；非运行/内容非法按 errorCode 提示。 */
  appendChatInput(
    runId: number | string,
    content: string,
  ): Promise<AiChatRunControlAck>;
  rollbackTurn(sessionId: string): Promise<boolean>;
  savePreference(modelKey?: null | string): Promise<void>;
  sessionTurns(
    sessionId: string,
    beforeSeq?: null | number,
    limit?: number,
  ): Promise<AiSessionTurnsResult>;
  /** 提交/更新反馈（PUT，幂等 upsert）；返回服务端校准后的反馈，清空后为 null。 */
  setTurnFeedback(
    sessionId: string,
    seq: number,
    payload: SetAiTurnFeedbackRequest,
  ): Promise<AiTurnFeedback | null>;
  /** 清空反馈（DELETE，幂等）；返回 null（已无反馈）。 */
  clearTurnFeedback(
    sessionId: string,
    seq: number,
  ): Promise<AiTurnFeedback | null>;
  /** 管理端回答反馈总览（权限 ai:usage:list）。 */
  feedbackOverview(days?: number): Promise<AiFeedbackOverview>;
  /** 管理端反馈明细分页（权限 ai:usage:list）。 */
  feedbackList(
    filter?: AiFeedbackQueryFilter,
  ): Promise<AiPageResult<AiFeedbackRecordItem>>;
  upload(file: File, onProgress?: AiUploadProgress): Promise<AiUploadResult>;
}

/** 上传实现（multipart）：仅在调用方没有注入自定义上传时使用。 */
export function createAiUpload(http: AiHttp): AiUploader {
  return async (file, onProgress) => {
    const body = new FormData();
    body.append('file', file);
    // 进度依赖底层 http 适配器透传 onUploadProgress（axios 系支持；不支持时不回调，仅少一个百分比）
    const config = onProgress
      ? {
          onUploadProgress: (event: UploadProgressEvent) => {
            if (event.total && event.total > 0) {
              onProgress(
                Math.min(100, Math.round((event.loaded / event.total) * 100)),
              );
            }
          },
        }
      : undefined;
    // 不手写 Content-Type：交给 http 适配器按 FormData 自动补 boundary
    return await http.post<AiUploadResult>(AiApiPath.Attachment, body, config);
  };
}

/**
 * 创建 AI 对话 API 客户端。
 * @param http 任意满足 {@link AiHttp} 的适配器（各端 `runtime.http`）
 * @param upload 可选自定义上传；缺省走 `/ai/attachment` + multipart
 */
export function createAiApi(http: AiHttp, upload?: AiUploader): AiApi {
  const uploader = upload ?? createAiUpload(http);
  const documentApi = createDocumentApi(http);
  return {
    config: async () => await http.get<AiRuntimeInfo>(AiApiPath.Config),
    savePreference: async (modelKey) => {
      await http.post<void>(AiApiPath.Preference, { modelKey });
    },
    grantConsent: async () => {
      await http.post<void>(AiApiPath.Consent);
    },
    generateDocument: async (payload) => await documentApi.generate(payload),
    confirmToolAction: async (actionId) =>
      await http.post<AiToolActionResult>(
        `${AiApiPath.ToolAction}/${encodeURIComponent(String(actionId))}/confirm`,
      ),
    cancelToolAction: async (actionId) =>
      await http.post<boolean>(
        `${AiApiPath.ToolAction}/${encodeURIComponent(String(actionId))}/cancel`,
      ),
    listOrchestrationRuns: async (sessionId, limit) =>
      await http.get<AiWorkflowRunSummary[]>(AiApiPath.OrchestrationRuns, {
        params: {
          sessionId,
          ...(limit !== undefined && limit > 0 ? { limit } : {}),
        },
      }),
    orchestrationPending: async (runId) =>
      await http.get<AiOrchestrationPendingSnapshot | null>(
        `${AiApiPath.OrchestrationRuns}/${encodeURIComponent(String(runId))}/pending`,
      ),
    resumeOrchestration: async (runId, runKey, payload) =>
      await http.post<AiOrchestrationResumeResult>(
        `${AiApiPath.OrchestrationRuns}/${encodeURIComponent(String(runId))}/resume`,
        { runKey, payload },
      ),
    revokeConsent: async () => {
      await http.delete<void>(AiApiPath.Consent);
    },
    pushState: async (runId) =>
      await http.get<AiPushTurnStateDto | null>(aiPushRunPath(runId, 'state')),
    pushPreempt: async (runId, payload) =>
      await http.post<AiPushTurnSignalResult>(
        aiPushRunPath(runId, 'preempt'),
        payload,
      ),
    pushStop: async (runId, payload) =>
      await http.post<AiPushTurnSignalResult>(
        aiPushRunPath(runId, 'stop'),
        payload,
      ),
    chatRunState: async (runId) =>
      await http.get<AiChatRunSnapshot | null>(aiChatRunStatePath(runId)),
    stopChat: async (runId, mode) =>
      await http.post<AiChatRunControlAck>(
        aiChatRunControlPath(runId, 'stop'),
        { ...(mode != null ? { mode } : {}) },
      ),
    appendChatInput: async (runId, content) =>
      await http.post<AiChatRunControlAck>(
        aiChatRunControlPath(runId, 'input'),
        { content },
      ),
    listSessions: async (pageNum = 1, pageSize = 20) =>
      await http.get<AiPageResult<AiSessionSummaryItem>>(
        `${AiApiPath.Session}/list`,
        { params: { pageNum, pageSize } },
      ),
    myQuota: async (modelKey) =>
      await http.get<AiMyQuotaVo>(AiApiPath.QuotaMy, {
        params: { modelKey },
      }),
    sessionTurns: async (sessionId, beforeSeq, limit = 20) =>
      await http.get<AiSessionTurnsResult>(
        `${AiApiPath.Session}/${encodeURIComponent(sessionId)}/turns`,
        { params: { beforeSeq, limit } },
      ),
    contextUsage: async (sessionId) =>
      await http.get<AiContextUsage | null>(
        `${AiApiPath.Session}/${encodeURIComponent(sessionId)}/context-usage`,
      ),
    compactions: async (sessionId, limit = 50) =>
      await http.get<AiChatCompactionItem[]>(
        `${AiApiPath.Session}/${encodeURIComponent(sessionId)}/compactions`,
        { params: limit > 0 ? { limit } : undefined },
      ),
    rollbackTurn: async (sessionId) =>
      await http.post<boolean>(
        `${AiApiPath.Session}/${encodeURIComponent(sessionId)}/rollback`,
      ),
    setTurnFeedback: async (sessionId, seq, payload) =>
      await http.put<AiTurnFeedback | null>(
        aiTurnFeedbackPath(sessionId, seq),
        payload,
      ),
    clearTurnFeedback: async (sessionId, seq) =>
      await http.delete<AiTurnFeedback | null>(
        aiTurnFeedbackPath(sessionId, seq),
      ),
    feedbackOverview: async (days = 7) =>
      await http.get<AiFeedbackOverview>(AiApiPath.FeedbackOverview, {
        params: { days },
      }),
    feedbackList: async (filter) => {
      const params: Record<string, unknown> = {
        pageNum: filter?.pageNum ?? 1,
        pageSize: filter?.pageSize ?? 20,
      };
      // 显式时间区间优先；未传区间时按 days 回退窗口（后端同样语义，默认 30）
      if (filter?.days != null) {
        params.days = filter.days;
      }
      if (filter?.beginTime) {
        params.beginTime = filter.beginTime;
      }
      if (filter?.endTime) {
        params.endTime = filter.endTime;
      }
      if (filter?.rating) {
        params.rating = filter.rating;
      }
      if (filter?.modelKey) {
        params.modelKey = filter.modelKey;
      }
      if (filter?.agentId !== null && filter?.agentId !== undefined) {
        params.agentId = filter.agentId;
      }
      if (filter?.reasonTag) {
        params.reasonTag = filter.reasonTag;
      }
      return await http.get<AiPageResult<AiFeedbackRecordItem>>(
        AiApiPath.FeedbackList,
        { params },
      );
    },
    deleteSession: async (sessionId) =>
      await http.delete<boolean>(
        `${AiApiPath.Session}/${encodeURIComponent(sessionId)}`,
      ),
    upload: uploader,
  };
}
