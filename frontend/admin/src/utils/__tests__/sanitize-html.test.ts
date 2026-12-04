import { describe, expect, it } from 'vitest';

import { sanitizeNoticeHtml } from '../sanitize-html';

describe('sanitizeNoticeHtml', () => {
  it('保留允许的排版标签', () => {
    const html = '<p>公告 <strong>正文</strong></p><ul><li>条目</li></ul>';
    expect(sanitizeNoticeHtml(html)).toBe(
      '<p>公告 <strong>正文</strong></p><ul><li>条目</li></ul>',
    );
  });

  it('移除 script/iframe 等危险标签与内容', () => {
    const html =
      '<p>正文</p><script>alert(1)</script><iframe src="https://x"></iframe>';
    const result = sanitizeNoticeHtml(html);
    expect(result).toBe('<p>正文</p>');
  });

  it('移除事件处理器与 javascript 协议链接', () => {
    const html =
      '<a href="javascript:alert(1)" onclick="alert(2)">点我</a><img src="x" onerror="alert(3)">';
    const result = sanitizeNoticeHtml(html);
    expect(result).not.toContain('onclick');
    expect(result).not.toContain('onerror');
    expect(result).not.toContain('javascript:');
    expect(result).toContain('点我');
  });

  it('空内容返回空串', () => {
    expect(sanitizeNoticeHtml(undefined)).toBe('');
    expect(sanitizeNoticeHtml('')).toBe('');
  });
});
