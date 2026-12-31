import type { MarkdownLabels } from '../mermaid/placeholder.js';

const CITE_CLASS = 'mud-md-cite';
/** 正文引用标记：仅识别 [数字]，且限定位数避免误伤超长数字片段。 */
const CITE_PATTERN = /\[(\d{1,9})\]/g;
/** 这些祖先内的文本属于代码或链接，不参与引用角标替换。 */
const CITE_SKIP_ANCESTOR = 'a, code, pre';

export interface CitationDecorationOptions {
  /** 本轮引用条数；≥1 时把正文 [k] 渲染为可点击角标，否则清理残留角标 */
  citationCount?: (() => number) | number;
  /** 角标可访问名称（index 为 1 基编号，默认使用 labels.citationFallback） */
  citationLabel?: (index: number) => null | string | undefined;
  labels: MarkdownLabels;
  /** 角标点击回调（index 为 1 基编号 k，与正文 [k] 一致） */
  onCitationClick?: (index: number) => void;
}

/** 把已生成的角标按钮还原为 [k] 纯文本，保证 citations 变化时可重复装饰。 */
function restoreCitationButtons(root: HTMLElement) {
  const doc = root.ownerDocument;
  for (const button of Array.from(
    root.querySelectorAll<HTMLButtonElement>(`.${CITE_CLASS}`),
  )) {
    const index = button.dataset.citeIndex ?? '';
    button.replaceWith(doc.createTextNode(index ? `[${index}]` : ''));
  }
}

/**
 * 把正文中的 [k] 标记替换为引用角标。
 *
 * 约束：只处理纯文本节点（跳过 a/code/pre）；只识别 1..citationCount 的编号，
 * 越界保持原样；重复调用先还原旧角标再重建，因此流式重绘与 citations 补帧都幂等。
 */
export function decorateCitations(
  root: HTMLElement,
  options: CitationDecorationOptions,
) {
  restoreCitationButtons(root);
  const rawCount = options.citationCount;
  const count =
    typeof rawCount === 'function'
      ? Math.max(0, Math.floor(rawCount()))
      : Math.max(0, Math.floor(rawCount ?? 0));
  if (count === 0 || !('createTreeWalker' in root.ownerDocument)) {
    return;
  }
  const doc = root.ownerDocument;
  const walker = doc.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  const targets: Text[] = [];
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const text = (node as Text).nodeValue ?? '';
    // 空文本、以及 a/code/pre 内的文本都不参与引用角标替换。
    if (!text || (node as Text).parentElement?.closest(CITE_SKIP_ANCESTOR)) {
      continue;
    }
    if (new RegExp(CITE_PATTERN.source, 'g').test(text)) {
      targets.push(node as Text);
    }
  }

  for (const textNode of targets) {
    const text = textNode.nodeValue ?? '';
    const parts: Node[] = [];
    let cursor = 0;
    for (const match of text.matchAll(new RegExp(CITE_PATTERN.source, 'g'))) {
      const offset = match.index ?? 0;
      const value = Number(match[1]);
      if (value < 1 || value > count) {
        continue;
      }
      if (offset > cursor) {
        parts.push(doc.createTextNode(text.slice(cursor, offset)));
      }
      const button = doc.createElement('button');
      button.type = 'button';
      button.className = CITE_CLASS;
      button.dataset.citeIndex = String(value);
      button.textContent = String(value);
      button.setAttribute(
        'aria-label',
        options.citationLabel?.(value) ??
          options.labels.citationFallback(value),
      );
      button.addEventListener('click', () => {
        options.onCitationClick?.(value);
      });
      parts.push(button);
      cursor = offset + match[0].length;
    }
    if (parts.length === 0) {
      continue;
    }
    if (cursor < text.length) {
      parts.push(doc.createTextNode(text.slice(cursor)));
    }
    const parent = textNode.parentNode;
    if (!parent) {
      continue;
    }
    for (const part of parts) {
      parent.insertBefore(part, textNode);
    }
    parent.removeChild(textNode);
  }
}
