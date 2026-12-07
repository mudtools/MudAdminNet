/**
 * Mermaid 渲染端口：装饰层与运行时之间的唯一接缝。
 *
 * 单测注入假端口即可跳过动态加载与真实 SVG 布局（happy-dom 没有布局能力）。
 */
import type { MermaidFailureReason } from './runtime.js';
import type { MermaidTheme, MermaidThemeMode } from './theme.js';

import { enqueueMermaidTask } from './runtime.js';
import { resolveMermaidTheme } from './theme.js';

export interface MermaidOptions {
  /** 单条消息最多渲染的图表数（默认 4） */
  maxDiagrams?: number;
  /** 单个图表源码上限（字符，默认 20_000） */
  maxSourceLength?: number;
  /** 主题来源：默认 auto，跟随 `<html class="dark">` */
  theme?: MermaidThemeMode;
  /** 单图渲染超时（毫秒，默认 8_000） */
  timeoutMs?: number;
}

export interface MermaidRenderContext {
  /** 图表在本次装饰中的序号，用于日志与临时节点 id */
  id: string;
  /** 任务失效判定：节点被替换或组件卸载后不再写回 */
  isStale: () => boolean;
  root: HTMLElement;
  theme: MermaidTheme;
}

export interface MermaidRenderPort {
  /** 渲染为净化后的 SVG 字符串；抛错表示失败 */
  render(source: string, context: MermaidRenderContext): Promise<string>;
}

export const DEFAULT_MERMAID_OPTIONS: Required<MermaidOptions> = {
  maxDiagrams: 4,
  maxSourceLength: 20_000,
  theme: 'auto',
  timeoutMs: 8_000,
};

export class MermaidRenderError extends Error {
  readonly reason: MermaidFailureReason;

  constructor(reason: MermaidFailureReason) {
    super(`Mermaid 渲染失败：${reason}`);
    this.name = 'MermaidRenderError';
    this.reason = reason;
  }
}

/** 默认端口：走模块级串行队列与动态加载。 */
export function createMermaidPort(
  options: MermaidOptions = {},
): MermaidRenderPort {
  const timeoutMs = options.timeoutMs ?? DEFAULT_MERMAID_OPTIONS.timeoutMs;
  return {
    render(source, context) {
      return new Promise<string>((resolve, reject) => {
        enqueueMermaidTask({
          doc: context.root.ownerDocument,
          isStale: context.isStale,
          onError: (reason) => reject(new MermaidRenderError(reason)),
          onSuccess: resolve,
          source,
          theme: context.theme,
          timeoutMs,
        });
      });
    },
  };
}

/** 解析装饰器入参：`true` / `undefined` 走默认值，`false` 表示关闭。 */
export function normalizeMermaidOptions(
  value: boolean | MermaidOptions | undefined,
): { enabled: boolean; options: Required<MermaidOptions> } {
  if (value === false) {
    return { enabled: false, options: { ...DEFAULT_MERMAID_OPTIONS } };
  }
  return {
    enabled: true,
    options: {
      ...DEFAULT_MERMAID_OPTIONS,
      ...(typeof value === 'object' ? value : {}),
    },
  };
}

/** 解析当前生效的主题（装饰器在每次装饰时调用一次）。 */
export function resolveThemeForRoot(
  root: HTMLElement,
  options: Required<MermaidOptions>,
): MermaidTheme {
  return resolveMermaidTheme(root, options.theme);
}
