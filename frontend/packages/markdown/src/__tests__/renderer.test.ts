import { describe, expect, it } from 'vitest';

import { createChatMarkdown, renderChatMarkdown } from '../core/renderer.js';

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

  it('表格单元格中的裸 br 标签渲染为真实换行，代码中的 br 保持字面量', () => {
    const html = renderChatMarkdown(
      [
        '| 档位 | 约束内容 |',
        '| --- | --- |',
        '| 扣5-10分 | ① 打瞌睡。[4]<br>② 不穿工装。[4]<br/>③ 消极怠工。[4] `<br>` |',
        '',
        '```html',
        '<br>',
        '```',
      ].join('\n'),
    );

    expect(html).not.toContain('&lt;br&gt;</td>');
    expect(html).toContain(
      '① 打瞌睡。[4]<br>② 不穿工装。[4]<br>③ 消极怠工。[4]',
    );
    expect(html).toContain('<code>&lt;br&gt;</code>');
    expect(html).toContain('&lt;br&gt;\n');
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

  it('M-01 mermaid 围栏输出图表占位，其它语言仍是普通代码块', () => {
    const mermaid = renderChatMarkdown(
      '```mermaid\nflowchart TD\n  A --> B\n```',
    );
    expect(mermaid).toContain('class="mud-md-mermaid"');
    expect(mermaid).toContain('data-mermaid-state="pending"');
    expect(mermaid).toContain('class="language-mermaid"');
    expect(mermaid).toContain('data-mermaid-action="toggle"');

    const uppercase = renderChatMarkdown('```Mermaid\nflowchart TD\n```');
    expect(uppercase).toContain('class="mud-md-mermaid"');

    const other = renderChatMarkdown('```ts\nconst a = 1;\n```');
    expect(other).not.toContain('mud-md-mermaid');
    expect(other).toContain('class="language-ts"');
  });

  it('mermaid:false 时保持普通代码块', () => {
    const html = renderChatMarkdown('```mermaid\nflowchart TD\n```', {
      mermaid: false,
    });
    expect(html).not.toContain('mud-md-mermaid');
    expect(html).toContain('class="language-mermaid"');
  });

  it('未闭合的 mermaid 围栏标记 truncated', () => {
    const html = createChatMarkdown().render(
      '```mermaid\nflowchart TD\n  A --> B',
      {
        truncatedFenceLine: 0,
      },
    );
    expect(html).toContain('data-mermaid-truncated="true"');
  });

  it('围栏行号不匹配时不标记 truncated', () => {
    const html = createChatMarkdown().render(
      '```mermaid\nflowchart TD\n  A --> B\n```',
      { truncatedFenceLine: 5 },
    );
    expect(html).not.toContain('data-mermaid-truncated');
  });

  it('maxLength 精确边界与自定义上限', () => {
    expect(renderChatMarkdown('a'.repeat(100_000))).not.toContain('内容过长');
    expect(renderChatMarkdown('a'.repeat(100_001))).toContain('内容过长');

    const custom = createChatMarkdown({ maxLength: 5 });
    expect(custom.render('12345')).not.toContain('内容过长');
    expect(custom.render('123456')).toContain('内容过长');
  });

  it('空输入返回空串，禁用外链新窗口与 breaks 时按选项输出', () => {
    expect(renderChatMarkdown('')).toBe('');
    const link = renderChatMarkdown('[x](https://example.com)', {
      openLinksInNewTab: false,
    });
    expect(link).not.toContain('target="_blank"');
    expect(
      renderChatMarkdown('第一行\n第二行', { breaks: false }),
    ).not.toContain('<br>');
  });

  it('允许远程图片时仍拦截不安全协议图片', () => {
    const html = renderChatMarkdown('![x](javascript:alert(1))', {
      allowRemoteImages: true,
    });
    expect(html).not.toContain('<img');
    expect(html).toContain('[图片] x');
  });

  it('注入 labels 覆盖截断提示与 Mermaid 按钮文案', () => {
    const html = renderChatMarkdown('```mermaid\nflowchart TD\n```', {
      labels: {
        contentTruncated: 'Too long',
        mermaid: { copy: 'Copy source', showCode: 'Show source' },
      },
    });
    expect(html).toContain('Copy source');
    expect(html).toContain('Show source');
    expect(
      renderChatMarkdown('a'.repeat(10), {
        labels: { contentTruncated: 'Too long' },
        maxLength: 5,
      }),
    ).toContain('Too long');
  });
});
