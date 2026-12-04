/**
 * 通知公告富文本白名单清洗。
 *
 * 公告内容来自编辑器（可能被低权限用户写入），直接 v-html 会形成存储型 XSS。
 * 这里用 DOMParser 解析后按标签/属性白名单重建，移除脚本、事件处理器与危险协议。
 */
const ALLOWED_TAGS = new Set([
  'A',
  'B',
  'BLOCKQUOTE',
  'BR',
  'CAPTION',
  'CODE',
  'COL',
  'COLGROUP',
  'DIV',
  'EM',
  'FONT',
  'H1',
  'H2',
  'H3',
  'H4',
  'H5',
  'H6',
  'HR',
  'I',
  'IMG',
  'LI',
  'OL',
  'P',
  'PRE',
  'S',
  'SPAN',
  'STRONG',
  'SUB',
  'SUP',
  'TABLE',
  'TBODY',
  'TD',
  'TFOOT',
  'TH',
  'THEAD',
  'TR',
  'U',
  'UL',
]);

const ALLOWED_ATTRIBUTES = new Set([
  'alt',
  'class',
  'colspan',
  'height',
  'href',
  'rel',
  'rowspan',
  'src',
  'target',
  'title',
  'width',
]);

const DANGEROUS_PROTOCOL = /^(?:data|javascript|vbscript):/i;

function sanitizeElement(element: Element): void {
  for (const child of [...element.children]) {
    if (!ALLOWED_TAGS.has(child.tagName)) {
      child.remove();
      continue;
    }

    for (const attribute of [...child.attributes]) {
      const name = attribute.name.toLowerCase();
      const value = attribute.value.trim();

      if (
        name.startsWith('on') ||
        name === 'srcdoc' ||
        !ALLOWED_ATTRIBUTES.has(name) ||
        (name === 'href' || name === 'src'
          ? DANGEROUS_PROTOCOL.test(value.replaceAll(/\s/g, ''))
          : false)
      ) {
        child.removeAttribute(attribute.name);
      }
    }

    sanitizeElement(child);
  }
}

export function sanitizeNoticeHtml(html: null | string | undefined): string {
  if (!html) {
    return '';
  }
  const document = new DOMParser().parseFromString(html, 'text/html');
  sanitizeElement(document.body);
  return document.body.innerHTML;
}
