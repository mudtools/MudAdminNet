import type { AiChatCitation } from '@mud/contracts/ai';

import type { InjectionKey } from 'vue';

import { inject } from 'vue';

/** 二次确认参数（与各端弹窗组件解耦） */
export interface AiViewConfirmOptions {
  title: string;
  content: string;
  okText?: string;
  cancelText?: string;
  /** 是否危险操作（删除类，强调色） */
  danger?: boolean;
}

/**
 * 共享对话视图的平台上下文（各端 `provide`，缺省实现只读降级）。
 *
 * 为什么不用 `window.*` 全局或 `@/` 别名：`@mud/ai` 同时被 admin 与 home 使用，
 * APP 端则完全另实现；平台差异（主题、权限、下载、确认弹窗）必须可注入，
 * 否则共享包会把某个应用的运行时变成隐式依赖。
 */
export interface AiViewContext {
  /** 是否可下载知识原文（对应 `ai:knowledge:read`） */
  canDownloadCitation(): boolean;
  /** 下载知识原文并触发保存；未提供时引用弹窗隐藏下载按钮 */
  downloadCitation?(citation: AiChatCitation): Promise<void>;
  /** 读取知识原文二进制供内嵌查看；未提供时引用弹窗隐藏「查看原文」入口 */
  loadCitationBlob?(citation: AiChatCitation): Promise<Blob>;
  /** 打开引用所属知识库；未提供时引用弹窗隐藏「查看知识库」入口 */
  openCitationSource?(citation: AiChatCitation): void;
  /** 二次确认；缺省用浏览器 confirm 兜底，保证删除类操作不会被静默执行 */
  confirm(options: AiViewConfirmOptions): Promise<boolean>;
}

/** 浏览器 confirm 兜底（平台未注入确认、组件未 provide 上下文时共用同一实现） */
export function browserConfirm(
  options: AiViewConfirmOptions,
): Promise<boolean> {
  return Promise.resolve(
    globalThis.confirm(`${options.title}\n\n${options.content}`),
  );
}

/** 缺省上下文：无下载能力、浏览器 confirm */
export const defaultAiViewContext: AiViewContext = {
  canDownloadCitation: () => false,
  confirm: browserConfirm,
};

export const AI_VIEW_CONTEXT: InjectionKey<AiViewContext> =
  Symbol('AiViewContext');

/** 读取平台上下文；未 provide 时返回缺省实现（组件不会因此报错） */
export function useAiViewContext(): AiViewContext {
  return inject(AI_VIEW_CONTEXT, defaultAiViewContext);
}
