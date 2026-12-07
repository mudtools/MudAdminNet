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
});
