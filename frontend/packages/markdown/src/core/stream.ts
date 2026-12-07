/**
 * 流式文本归一化。
 *
 * SSE 增量可能停在任意位置（半个围栏、\r\n、零宽字符），
 * 渲染前统一换行并补齐未闭合的围栏代码块，避免出现整段排版抖动。
 *
 * Mermaid 例外：半截图表源码没有渲染价值，补闭合围栏会让它被当成完整图表块，
 * 因此只识别、不补齐，由渲染层标记为 `truncated`。
 */
import { isMermaidFence } from './mermaid/placeholder.js';

export interface UnclosedFence {
  /** 围栏信息串（如 mermaid、ts） */
  info: string;
  /** 围栏起始行号（0 基） */
  line: number;
  /** 打开围栏的标记（反引号或波浪号，长度即最小闭合长度） */
  marker: string;
}

/** 打开/关闭围栏：3 个以上反引号或波浪号，可带信息串。 */
const FENCE_PATTERN = /^\s*(`{3,}|~{3,})\s*(.*)$/;

/**
 * 返回最后一个未闭合围栏的信息；没有则返回 null。
 *
 * 关闭围栏必须与打开围栏同字符且长度不短于打开围栏（CommonMark 语义），
 * 因此半截输出不会被误判为已闭合。
 */
export function findUnclosedFence(markdown: string): null | UnclosedFence {
  let open: null | UnclosedFence = null;
  (markdown ?? '').split('\n').forEach((line, index) => {
    const matched = FENCE_PATTERN.exec(line);
    if (!matched) {
      return;
    }
    const marker = matched[1] ?? '';
    const rest = (matched[2] ?? '').trim();
    if (!open) {
      open = { info: rest, line: index, marker };
      return;
    }
    if (
      marker[0] === open.marker[0] &&
      marker.length >= open.marker.length &&
      rest === ''
    ) {
      open = null;
    }
  });
  return open;
}

/** 是否存在未闭合的围栏代码块（``` 或 ~~~）。 */
export function hasUnclosedFence(markdown: string): boolean {
  return findUnclosedFence(markdown) !== null;
}

/** 渲染前归一化：统一换行、去掉 NUL、补齐未闭合围栏（Mermaid 围栏除外）。 */
export function normalizeStreamingMarkdown(markdown: string): string {
  const text = (markdown ?? '')
    .replaceAll('\r\n', '\n')
    .replaceAll('\r', '\n')
    .replaceAll('\u0000', '');
  const unclosed = findUnclosedFence(text);
  if (!unclosed || isMermaidFence(unclosed.info)) {
    return text;
  }
  return `${text}\n${unclosed.marker}`;
}
