import { describe, expect, it } from 'vitest';

import { renderChatMarkdown } from '../core/renderer.js';

describe('renderChatMarkdown', () => {
  it('渲染标题、列表、表格与围栏代码块', () => {
    const html = renderChatMarkdown(
      [
        '# 结论',
        '',
        '- 第一项',
        '- 第二项',
        '',
        '| 姓名 | 部门 |',
        '| --- | --- |',
        '| 张三 | 研发 |',
        '',
        '```ts',
        'const a = 1;',
        '```',
      ].join('\n'),
    );

    expect(html).toContain('<h1>结论</h1>');
    expect(html).toContain('<ul>');
    expect(html).toContain('<table>');
    expect(html).toContain('<th>姓名</th>');
    expect(html).toContain('class="language-ts"');
  });

  it('对话场景把单个换行渲染为 <br>', () => {
    expect(renderChatMarkdown('第一行\n第二行')).toContain('<br>');
  });

  it('自动识别裸链接并补外链属性', () => {
    const html = renderChatMarkdown('参考 https://example.com/doc 的说明');
    expect(html).toContain('href="https://example.com/doc"');
    expect(html).toContain('target="_blank"');
    expect(html).toContain('rel="noopener noreferrer"');
  });

  it('超长内容截断并给出提示', () => {
    const html = renderChatMarkdown('a'.repeat(100_001));
    expect(html).toContain('内容过长，已截断显示');
  });

  it('允许远程图片时才输出 img 元素', () => {
    const disabled = renderChatMarkdown('![示意](https://example.com/a.png)');
    expect(disabled).not.toContain('<img');
    expect(disabled).toContain('[图片] 示意');

    const enabled = renderChatMarkdown('![示意](https://example.com/a.png)', {
      allowRemoteImages: true,
    });
    expect(enabled).toContain('<img');
    expect(enabled).toContain('alt="示意"');
  });
});
