/**
 * Mermaid 源码与输出净化。
 *
 * Mermaid 是新增的信任边界：它自己解析图表文本并产出 SVG，`markdown-it` 的
 * `html:false` 不覆盖这一层。这里做三道处理：
 * 1. 渲染前剥离可覆盖全局安全配置的指令（`%%{init:...}%%` 与 YAML frontmatter）；
 * 2. 渲染后用 DOMPurify（SVG profile）净化，并额外禁用一切 `on*` 事件属性；
 * 3. 用钩子把 `<a>` 的链接收敛到 `isSafeUrl`，安全时补 `target`/`rel`。
 *
 * 不在共享包里手写 SVG 树遍历：自研净化器比 DOMPurify 更易出错。
 */
import { isSafeUrl } from '../url-policy.js';

/** `%%{init: {...}}%%` / `%%{initialize: {...}}%%`（可跨行）。 */
const INIT_DIRECTIVE = /%%\{\s*init(?:ialize)?\s*:[\s\S]*?\}%%/gi;

/** 图表开头的 YAML frontmatter：同样可以覆盖 `config.securityLevel` 等键。 */
const FRONTMATTER = /^\s*---\r?\n[\s\S]*?\r?\n---\r?\n?/;

/**
 * 剥离不安全指令，保留图种声明与常规语法。
 *
 * 注意：只删除 `init`/`initialize` 指令块与 frontmatter，不删除 `%% 注释`。
 */
export function stripUnsafeDirectives(source: string): string {
  return (source ?? '')
    .replace(FRONTMATTER, '')
    .replace(INIT_DIRECTIVE, '')
    .trim();
}

/** DOMPurify 属性钩子：无论 tag 在哪个命名空间，一律丢弃事件属性。 */
export function blockEventAttributes(
  _node: Element,
  data: { attrName: string; keepAttr: boolean },
): void {
  if (/^on/i.test(data.attrName)) {
    data.keepAttr = false;
  }
}

/** DOMPurify 链接钩子：与 Markdown 链接策略保持一致（href/xlink:href 分别判定）。 */
export function applyLinkPolicy(anchor: Element): void {
  let hasSafe = false;
  for (const name of ['href', 'xlink:href']) {
    const value = anchor.getAttribute(name);
    if (value === null) {
      continue;
    }
    if (isSafeUrl(value)) {
      hasSafe = true;
      continue;
    }
    anchor.removeAttribute(name);
  }
  if (hasSafe) {
    anchor.setAttribute('target', '_blank');
    anchor.setAttribute('rel', 'noopener noreferrer');
  }
}

/**
 * 净化 Mermaid 渲染产物。
 *
 * @param svg Mermaid `render()` 返回的 SVG 字符串
 * @returns 净化后的 SVG 字符串；输入不是 SVG 时返回空串（调用方降级为源码）
 */
export async function sanitizeMermaidSvg(
  svg: string,
  doc: Document | undefined = globalThis.document,
): Promise<string> {
  if (!/<svg[\s>]/i.test(svg ?? '')) {
    return '';
  }
  const { default: purify } = await import('dompurify');

  const attributeHook = (
    node: Element,
    data: { attrName: string; keepAttr: boolean },
  ) => {
    blockEventAttributes(node, data);
  };
  const afterHook = (node: Element) => {
    if (node.tagName.toLowerCase() === 'a') {
      applyLinkPolicy(node);
    }
  };

  purify.addHook('uponSanitizeAttribute', attributeHook);
  purify.addHook('afterSanitizeAttributes', afterHook);
  let purified: string;
  try {
    purified = String(
      purify.sanitize(svg, {
        ADD_TAGS: ['foreignObject'],
        FORBID_TAGS: ['embed', 'iframe', 'object', 'script'],
        RETURN_TRUSTED_TYPE: false,
        USE_PROFILES: { svg: true, svgFilters: true },
      }),
    );
  } finally {
    purify.removeHook('uponSanitizeAttribute', attributeHook);
    purify.removeHook('afterSanitizeAttributes', afterHook);
  }
  if (!purified) {
    return '';
  }
  return enforceSvgPolicy(purified, doc);
}

const DANGEROUS_TAGS = new Set(['embed', 'iframe', 'object', 'script']);

/**
 * 净化结果兜底：逐元素再剥离事件属性与实际危险标签、收敛链接协议。
 * 不依赖 DOMPurify 钩子在特殊 DOM 实现（如测试环境）下的触发细节。
 */
function enforceSvgPolicy(svg: string, doc: Document | undefined): string {
  if (!doc) {
    return svg;
  }
  const container = doc.createElement('div');
  container.innerHTML = svg;
  for (const element of Array.from(container.querySelectorAll('*'))) {
    if (DANGEROUS_TAGS.has(element.tagName.toLowerCase())) {
      element.remove();
      continue;
    }
    for (const attribute of Array.from(element.attributes)) {
      if (/^on/i.test(attribute.name)) {
        element.removeAttribute(attribute.name);
      }
    }
    if (element.tagName.toLowerCase() === 'a') {
      applyLinkPolicy(element);
    }
  }
  return container.innerHTML;
}
