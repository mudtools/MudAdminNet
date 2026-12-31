import { describe, expect, it } from 'vitest';

import {
  applyLinkPolicy,
  blockEventAttributes,
  sanitizeMermaidSvg,
  stripUnsafeDirectives,
} from '../core/mermaid/sanitize.js';

describe('Mermaid 净化策略', () => {
  it('SEC-09 剥离 init 指令与 YAML frontmatter', () => {
    const source = [
      '---',
      'config:',
      '  securityLevel: loose',
      '---',
      '%%{init: {"securityLevel":"loose","themeCSS":"*{display:none}"}}%%',
      'flowchart TD',
      '  A-->B',
    ].join('\n');

    const cleaned = stripUnsafeDirectives(source);

    expect(cleaned).not.toContain('securityLevel');
    expect(cleaned).not.toContain('themeCSS');
    expect(cleaned).toContain('flowchart TD');
  });

  it('SEC-09b 保留 %% 注释与图种声明', () => {
    const cleaned = stripUnsafeDirectives('%% 这是注释\nflowchart TD\n  A-->B');
    expect(cleaned).toContain('%% 这是注释');
    expect(cleaned).toContain('flowchart TD');
  });

  it('SEC-10 javascript: 链接被摘掉 href', () => {
    const anchor = document.createElement('a');
    anchor.setAttribute('href', 'javascript:alert(1)');

    applyLinkPolicy(anchor);

    expect(anchor.hasAttribute('href')).toBe(false);
  });

  it('SEC-13 安全外链补 target/rel', () => {
    const anchor = document.createElement('a');
    anchor.setAttribute('href', 'https://example.com/doc');

    applyLinkPolicy(anchor);

    expect(anchor.getAttribute('href')).toBe('https://example.com/doc');
    expect(anchor.getAttribute('target')).toBe('_blank');
    expect(anchor.getAttribute('rel')).toBe('noopener noreferrer');
  });

  it('SEC-12 事件属性一律丢弃', () => {
    const data = { attrName: 'onload', keepAttr: true };
    blockEventAttributes(document.createElement('text'), data);
    expect(data.keepAttr).toBe(false);

    const safe = { attrName: 'fill', keepAttr: true };
    blockEventAttributes(document.createElement('text'), safe);
    expect(safe.keepAttr).toBe(true);
  });

  it('非 SVG 产物返回空串（由调用方降级为源码）', async () => {
    expect(await sanitizeMermaidSvg('<div>error</div>')).toBe('');
  });

  it('真实 DOMPurify 净化 SVG 时移除事件属性与危险链接', async () => {
    const cleaned = await sanitizeMermaidSvg(
      [
        '<svg xmlns="http://www.w3.org/2000/svg" onload="alert(1)">',
        '<a href="javascript:alert(1)">危险</a>',
        '<a href="https://example.com/doc">安全</a>',
        '<text onclick="alert(1)">节点</text>',
        '</svg>',
      ].join(''),
    );

    expect(cleaned).toContain('节点');
    expect(cleaned).not.toContain('onload');
    expect(cleaned).not.toContain('onclick');
    expect(cleaned).not.toContain('javascript:');
    expect(cleaned).toContain('target="_blank"');
    expect(cleaned).toContain('rel="noopener noreferrer"');
  });

  it('真实 DOMPurify 净化含脚本的 SVG 时移除脚本内容', async () => {
    const cleaned = await sanitizeMermaidSvg(
      '<svg xmlns="http://www.w3.org/2000/svg"><script>alert(1)</script><text>节点</text></svg>',
    );
    expect(cleaned).not.toContain('<script');
    expect(cleaned).not.toContain('alert(1)');
  });

  it('多段 init 指令与 CRLF frontmatter 均被剥离', () => {
    const source = [
      '---',
      'config:',
      '  securityLevel: loose',
      '---',
      '%%{init: {"theme":"dark"}}%%',
      '%%{initialize: {"securityLevel":"loose"}}%%',
      'flowchart TD',
      '  A-->B',
    ].join('\r\n');
    const cleaned = stripUnsafeDirectives(source);
    expect(cleaned).not.toContain('securityLevel');
    expect(cleaned).not.toContain('init');
    expect(cleaned).toContain('flowchart TD');
  });

  it('applyLinkPolicy 对无 href 与 xlink:href 链接按策略处理', () => {
    const noHref = document.createElement('a');
    applyLinkPolicy(noHref);
    expect(noHref.hasAttribute('href')).toBe(false);

    const xlink = document.createElement('a');
    xlink.setAttribute('xlink:href', 'javascript:alert(1)');
    applyLinkPolicy(xlink);
    expect(xlink.hasAttribute('xlink:href')).toBe(false);
  });
});
