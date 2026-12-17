import type {
  AiChatCompactionItem,
  AiChatId,
  AiContextUsage,
  AiMyQuotaVo,
  AiPageResult,
  AiRuntimeInfo,
  AiSessionSummaryItem,
  AiSessionTurnsResult,
  AiToolActionResult,
  AiUploadResult,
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
  Config = '/ai/config',
  Consent = '/ai/consent',
  Preference = '/ai/preference',
  /** 我的额度：当前会话绑定模型下的生效上限与今日已用量 */
  QuotaMy = '/ai/quota/my',
  Session = '/ai/session',
  /** M4 提议 + 确认：工具动作确认/取消 */
  ToolAction = '/ai/tool/action',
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
  /** 取消文档提案（M4）：仅 Pending 可取消，已取消视为成功。 */
  cancelToolAction(actionId: AiChatId): Promise<boolean>;
  listSessions(
    pageNum?: number,
    pageSize?: number,
  ): Promise<AiPageResult<AiSessionSummaryItem>>;
  /** 我的额度（权限 ai:chat:use；modelKey 为当前会话绑定模型） */
  myQuota(modelKey: string): Promise<AiMyQuotaVo>;
  revokeConsent(): Promise<void>;
  rollbackTurn(sessionId: string): Promise<boolean>;
  savePreference(modelKey?: null | string): Promise<void>;
  sessionTurns(
    sessionId: string,
    beforeSeq?: null | number,
    limit?: number,
  ): Promise<AiSessionTurnsResult>;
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
    revokeConsent: async () => {
      await http.delete<void>(AiApiPath.Consent);
    },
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
    deleteSession: async (sessionId) =>
      await http.delete<boolean>(
        `${AiApiPath.Session}/${encodeURIComponent(sessionId)}`,
      ),
    upload: uploader,
  };
}
