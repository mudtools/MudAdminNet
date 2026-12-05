import type { AiApi } from '@mud/core/ai';

import type { AiViewConfirmOptions } from './provider';

/** 确认弹窗参数（共享视图 → 各端弹窗组件的唯一契约） */
export type AiConfirmOptions = AiViewConfirmOptions;

/**
 * 平台能力注入（各端 `useXxxAiPlatform()` 产生）：
 * 共享视图只消费这些能力，不读取任何应用单例。
 */
export interface AiDialogPlatform {
  api: AiApi;
  /** 对话流完整地址（各端 baseURL 不同） */
  streamUrl: string;
  getAccessToken(): null | string;
  getClientId(): null | string;
  onUnauthorized?(): void;
  /** 平台统一确认弹窗；缺省由视图用浏览器 confirm 兜底 */
  confirm?(options: AiConfirmOptions): Promise<boolean>;
  hasPermission(code: string): boolean;
  openModelConfig?(): void;
  /** 行级/码级下载能力；缺省按 hasPermission('ai:knowledge:read') 兜底 */
  canDownloadCitation?(): boolean;
  /** 引用原文下载（业务端可只读不提供） */
  downloadCitation?(
    citation: import('@mud/contracts/ai').AiChatCitation,
  ): Promise<void>;
  /** 打开引用所属知识库（各端自行决定路由/落地方式）；缺省不展示入口 */
  openCitationSource?(
    citation: import('@mud/contracts/ai').AiChatCitation,
  ): void;
  isDark?(): boolean;
}
