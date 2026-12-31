import type { ScheduleReset } from './decorator/code-blocks.js';
import type { MermaidOptions, MermaidRenderPort } from './mermaid/index.js';
import type { MarkdownLabelsInput } from './mermaid/placeholder.js';

/**
 * 渲染结果装饰器（实例级）。
 *
 * 相比旧的 `decorateMarkdownDom(root)`，这里多做了三件事：
 * 1. 表格包裹、复制按钮、代码高亮、Mermaid 调度统一由实例编排；
 * 2. 具备生命周期：`dispose()` 后队列任务与定时器全部失效，不再写回 DOM；
 * 3. 流式期间只做同步装饰，Mermaid 等到结束帧才渲染（避免整树重写反复销毁图表）。
 */
import { copyText as defaultCopyText } from './clipboard.js';
import { decorateCitations } from './decorator/citations.js';
import { decorateCodeBlocks } from './decorator/code-blocks.js';
import { createMermaidDecorator } from './decorator/mermaid.js';
import { decorateTables } from './decorator/tables.js';
import { resolveMarkdownLabels } from './mermaid/placeholder.js';

export interface MarkdownDecoratorOptions {
  /** 复制实现（默认内置 Clipboard + execCommand 回落） */
  copyText?: (text: string) => Promise<void>;
  /** 本轮引用条数；≥1 时把正文 [k] 渲染为可点击角标，否则清理残留角标 */
  citationCount?: (() => number) | number;
  /** 角标可访问名称（index 为 1 基编号，默认使用 labels.citationFallback） */
  citationLabel?: (index: number) => null | string | undefined;
  /** 角标点击回调（index 为 1 基编号 k，与正文 [k] 一致） */
  onCitationClick?: (index: number) => void;
  /** 代码块高亮回调（PC 注入 Prism；APP 不传） */
  highlight?: (code: HTMLElement, language: null | string) => void;
  /** 界面文案覆盖（端侧可传入 i18n 结果） */
  labels?: MarkdownLabelsInput;
  mermaid?: boolean | MermaidOptions;
  /** 测试注入：跳过动态 import 与真实布局 */
  mermaidPort?: MermaidRenderPort;
}

export interface MarkdownDecorator {
  /**
   * 对渲染后的容器做幂等装饰。
   * `streaming` 为 true 时只做表格/复制/高亮，不渲染 Mermaid。
   */
  decorate(root: HTMLElement, state?: { streaming?: boolean }): void;
  /** 取消该实例全部排队任务、定时器并断开观察器 */
  dispose(): void;
}

let decoratorSequence = 0;

export function createMarkdownDecorator(
  options: MarkdownDecoratorOptions = {},
): MarkdownDecorator {
  const labels = resolveMarkdownLabels(options.labels);
  const copy = options.copyText ?? defaultCopyText;
  const highlighted = new WeakSet<HTMLElement>();
  const instanceId = String((decoratorSequence += 1));
  const timers = new Set<ReturnType<typeof setTimeout>>();
  let disposed = false;

  const scheduleReset: ScheduleReset = (callback, delayMs = 1500) => {
    const timer = setTimeout(() => {
      timers.delete(timer);
      callback();
    }, delayMs);
    timers.add(timer);
    return () => {
      if (timers.delete(timer)) {
        clearTimeout(timer);
      }
    };
  };

  const mermaidDecorator = createMermaidDecorator({
    copyText: copy,
    instanceId,
    labels,
    mermaid: options.mermaid,
    mermaidPort: options.mermaidPort,
    scheduleReset,
  });

  function decorate(root: HTMLElement, state?: { streaming?: boolean }) {
    if (disposed || !root) {
      return;
    }
    decorateTables(root);
    decorateCodeBlocks(root, {
      copyText: copy,
      highlight: options.highlight,
      highlighted,
      instanceId,
      labels,
      scheduleReset,
    });
    decorateCitations(root, {
      citationCount: options.citationCount,
      citationLabel: options.citationLabel,
      labels,
      onCitationClick: options.onCitationClick,
    });
    mermaidDecorator.decorate(root, state?.streaming === true);
  }

  function dispose() {
    disposed = true;
    for (const timer of timers) {
      clearTimeout(timer);
    }
    timers.clear();
    mermaidDecorator.dispose();
  }

  return { decorate, dispose };
}
