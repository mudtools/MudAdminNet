import type { AiChatStreamChunk, AiMyQuotaVo } from '@mud/contracts/ai';
import type { AiApi } from '@mud/core/ai';

import type { VNode } from 'vue';

import type { MarkdownTable } from './markdown-tables';
import type { AiViewConfirmOptions } from './provider';

/** 确认弹窗参数（共享视图 → 各端弹窗组件的唯一契约） */
export type AiConfirmOptions = AiViewConfirmOptions;

/** 「保存为文档」对话框提交的参数：docx 用正文，xlsx 用 Markdown 里解析出的表格 */
export interface AiDocumentSavePayload {
  format: 'docx' | 'xlsx';
  tables: MarkdownTable[];
  title: string;
}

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
  /** 原始 message 帧透传（供编排试跑画布节点高亮消费）；不改动对话状态机 */
  onStreamChunk?(chunk: AiChatStreamChunk): void;
  /** 平台统一确认弹窗；缺省由视图用浏览器 confirm 兜底 */
  confirm?(options: AiConfirmOptions): Promise<boolean>;
  /**
   * 带「本次会话不再提示」复选框的确认（PRD DES-01 覆盖确认）；
   * 未注入时视图回落到 {@link confirm}，忽略复选框记忆。
   */
  confirmWithCheckbox?(
    options: AiConfirmOptions & {
      checkboxDefault?: boolean;
      checkboxLabel: string;
    },
  ): Promise<{ checked: boolean; confirmed: boolean }>;
  hasPermission(code: string): boolean;
  /**
   * 是否注入「本轮参数调试」入口：
   * 仅管理端开启，业务端/移动端不暴露采样覆盖面板。
   */
  debugSampling?: boolean;
  openModelConfig?(): void;
  /** 打开智能体管理：各端路由不同，由平台注入；未注入时引导态隐藏对应按钮 */
  openAgentConfig?(): void;
  /** 打开文档中心：各端路由不同，由平台注入；未注入时不展示「打开文档中心」深链 */
  openDocumentCenter?(): void;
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
  /** 读取引用原文二进制供内嵌查看器预览；无权限/不支持时缺省不提供，隐藏原文入口 */
  loadCitationBlob?(
    citation: import('@mud/contracts/ai').AiChatCitation,
  ): Promise<Blob>;
  /** 渲染模型供应商品牌图标；未注入时视图回退通用图标 */
  renderModelIcon?(provider?: null | string): VNode;
  /** 「我的额度」提示文案（各端按自身语言包格式化）；未注入则不展示 */
  formatQuotaHint?(quota: AiMyQuotaVo): string;
}
