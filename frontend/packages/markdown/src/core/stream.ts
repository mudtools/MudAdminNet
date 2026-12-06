/**
 * 流式文本归一化。
 *
 * SSE 增量可能停在任意位置（半个围栏、\r\n、零宽字符），
 * 渲染前统一换行并补齐未闭合的围栏代码块，避免出现整段排版抖动。
 */

/** 是否存在未闭合的围栏代码块（``` 或 ~~~）。 */
export function hasUnclosedFence(markdown: string): boolean {
  let open = false;
  for (const line of (markdown ?? '').split('\n')) {
    if (/^\s*(```|~~~)/.test(line)) {
      open = !open;
    }
  }
  return open;
}

/** 渲染前归一化：统一换行、去掉 NUL、补齐未闭合围栏。 */
export function normalizeStreamingMarkdown(markdown: string): string {
  const text = (markdown ?? '')
    .replaceAll('\r\n', '\n')
    .replaceAll('\r', '\n')
    .replaceAll('\u0000', '');
  return hasUnclosedFence(text) ? `${text}\n\`\`\`` : text;
}
