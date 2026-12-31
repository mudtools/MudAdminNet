import { describe, expect, it } from 'vitest';

import { safeImageUrl, safeLinkUrl } from '../url';

describe('tiptap 链接地址白名单', () => {
  it.each([
    ['https://example.com', 'https://example.com'],
    [' http://example.com/a?b=1 ', 'http://example.com/a?b=1'],
    ['mailto:a@b.com', 'mailto:a@b.com'],
    ['/docs/readme', '/docs/readme'],
    ['#anchor', '#anchor'],
  ])('允许安全链接 %s', (input, expected) => {
    expect(safeLinkUrl(input)).toBe(expected);
  });

  it.each([
    '',
    '   ',
    'javascript:alert(1)',
    'JavaScript:alert(1)',
    'vbscript:msgbox(1)',
    'data:text/html,<script>alert(1)</script>',
    'java\tscript:alert(1)',
    'https://example.com/\u0000bad',
  ])('拒绝危险链接 %s', (input) => {
    expect(safeLinkUrl(input)).toBeNull();
  });

  it('图片地址只允许 http/https 与相对路径', () => {
    expect(safeImageUrl('https://cdn.example.com/a.png')).toBe(
      'https://cdn.example.com/a.png',
    );
    expect(safeImageUrl('//cdn.example.com/a.png')).toBe(
      '//cdn.example.com/a.png',
    );
    expect(safeImageUrl('/static/a.png')).toBe('/static/a.png');
    expect(safeImageUrl('mailto:a@b.com')).toBeNull();
    expect(safeImageUrl('data:image/svg+xml;base64,abc')).toBeNull();
    expect(safeImageUrl('javascript:alert(1)')).toBeNull();
  });
});
