import { describe, expect, it } from 'vitest';

import { renderChatMarkdown } from '../core/renderer.js';
import { normalizeStreamingMarkdown } from '../core/stream.js';
import { isSafeUrl } from '../core/url-policy.js';

describe('Markdown 渲染安全用例（SEC-01 ~ SEC-08）', () => {
  it('SEC-01 原始 script 标签作为文本输出', () => {
    const html = renderChatMarkdown('<script>alert(1)</script>');
    expect(html).not.toContain('<script');
    expect(html).toContain('&lt;script&gt;');
  });

  it('SEC-02 javascript: 图片降级为 alt 文本', () => {
    const html = renderChatMarkdown('![x](javascript:alert(1))');
    expect(html).not.toContain('<img');
    expect(html).not.toContain('href="javascript:');
    expect(html).toContain('[图片] x');
  });

  it('SEC-03 javascript: 链接丢弃 href 但保留可读文本', () => {
    const html = renderChatMarkdown('[点我](javascript:alert(1))');
    expect(html).not.toContain('href="javascript:');
    expect(html).toContain('点我');
    expect(html).toContain('mud-md-link-unsafe');
  });

  it('SEC-04 正常外链新窗口打开并补 rel', () => {
    const html = renderChatMarkdown('[示例](https://a.com)');
    expect(html).toContain('target="_blank"');
    expect(html).toContain('rel="noopener noreferrer"');
  });

  it('SEC-05 原始 img 标签不产生图片元素', () => {
    const html = renderChatMarkdown('<img src=x onerror=alert(1)>');
    expect(html).not.toContain('<img');
    expect(html).toContain('&lt;img');
  });

  it('SEC-06 data: 协议链接被丢弃', () => {
    const html = renderChatMarkdown(
      '[x](data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==)',
    );
    expect(html).not.toContain('href="data:');
  });

  it('SEC-07 远程图片默认不加载，只输出 alt 与链接', () => {
    const html = renderChatMarkdown('![x](https://a.com/x.png)');
    expect(html).not.toContain('<img');
    expect(html).toContain('href="https://a.com/x.png"');
    expect(html).toContain('[图片] x');
  });

  it('SEC-09 br 只放行无属性裸标签，带属性或脚本内容仍被转义', () => {
    const html = renderChatMarkdown(
      '甲<br onclick="alert(1)">乙<br class="x">丙<script>alert(2)</script><br/>丁',
    );
    expect(html).not.toContain('<br onclick');
    expect(html).not.toContain('<br class');
    expect(html).not.toContain('<script');
    expect(html).toContain('&lt;br onclick=&quot;alert(1)&quot;&gt;');
    expect(html).toContain('丙&lt;script&gt;alert(2)&lt;/script&gt;<br>丁');
  });

  it('SEC-08 未闭合围栏不抛错，按代码块渲染', () => {
    const source = normalizeStreamingMarkdown('```js\nconst a = 1;');
    expect(source.endsWith('```')).toBe(true);
    const html = renderChatMarkdown(source);
    expect(html).toContain('<pre>');
    expect(html).toContain('const a = 1;');
  });
});

describe('isSafeUrl', () => {
  it('只放行 http/https/mailto 与相对地址', () => {
    expect(isSafeUrl('https://a.com/x')).toBe(true);
    expect(isSafeUrl('http://a.com/x')).toBe(true);
    expect(isSafeUrl('mailto:a@b.com')).toBe(true);
    expect(isSafeUrl('/relative/path')).toBe(true);
    expect(isSafeUrl('javascript:alert(1)')).toBe(false);
    expect(isSafeUrl('java\tscript:alert(1)')).toBe(false);
    expect(isSafeUrl('data:text/html;base64,AAAA')).toBe(false);
    expect(isSafeUrl('vbscript:msgbox(1)')).toBe(false);
    expect(isSafeUrl('file:///etc/passwd')).toBe(false);
    expect(isSafeUrl('')).toBe(false);
  });
});
