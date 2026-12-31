import type { MarkdownLabels } from '../mermaid/placeholder.js';

import { MERMAID_FIGURE_CLASS } from '../mermaid/placeholder.js';

const COPY_CLASS = 'mud-md-copy';

export type ScheduleReset = (
  callback: () => void,
  delayMs?: number,
) => () => void;

export interface CodeBlockDecorationOptions {
  copyText: (text: string) => Promise<void>;
  /** 代码块高亮回调（PC 注入 Prism；APP 不传） */
  highlight?: (code: HTMLElement, language: null | string) => void;
  /** 已高亮节点集合：保证重复 decorate 不重复执行高亮 */
  highlighted: WeakSet<HTMLElement>;
  /** 装饰器实例标识：实例重建后替换旧按钮，避免沿用旧文案与闭包 */
  instanceId: string;
  labels: MarkdownLabels;
  scheduleReset: ScheduleReset;
}

/** 给普通代码块补复制按钮与高亮；Mermaid 源码块由图表工具条负责。 */
export function decorateCodeBlocks(
  root: HTMLElement,
  options: CodeBlockDecorationOptions,
) {
  for (const pre of Array.from(root.querySelectorAll('pre'))) {
    if (pre.closest(`.${MERMAID_FIGURE_CLASS}`)) {
      continue;
    }
    const code = pre.querySelector('code');
    if (!code) {
      continue;
    }
    const language =
      Array.from(code.classList)
        .find((name) => name.startsWith('language-'))
        ?.slice('language-'.length) ?? null;
    if (!options.highlighted.has(code)) {
      options.highlighted.add(code);
      options.highlight?.(code, language);
    }
    const existing = pre.querySelector<HTMLButtonElement>(`.${COPY_CLASS}`);
    if (existing) {
      if (existing.dataset.decorator === options.instanceId) {
        continue;
      }
      existing.remove();
    }
    const button = root.ownerDocument.createElement('button');
    button.type = 'button';
    button.className = COPY_CLASS;
    button.dataset.decorator = options.instanceId;
    button.textContent = options.labels.copy;
    let cancelReset: (() => void) | null = null;
    const scheduleFeedbackReset = () => {
      cancelReset?.();
      cancelReset = options.scheduleReset(() => {
        button.textContent = options.labels.copy;
      });
    };
    button.addEventListener('click', async () => {
      try {
        await options.copyText(code.textContent ?? '');
        button.textContent = options.labels.copied;
      } catch {
        button.textContent = options.labels.copyFailed;
      }
      scheduleFeedbackReset();
    });
    pre.append(button);
  }
}
