import { describe, expect, it } from 'vitest';

import { deriveDocumentTitle } from '../document-title.js';

describe('deriveDocumentTitle', () => {
  it('取首个非空行并去掉 Markdown 前缀', () => {
    expect(deriveDocumentTitle('## 季度经营分析\n\n正文')).toBe('季度经营分析');
    expect(deriveDocumentTitle('\n\n> 引用开头\n正文')).toBe('引用开头');
    expect(deriveDocumentTitle('- 列表开头')).toBe('列表开头');
  });

  it('空内容回退到默认标题', () => {
    expect(deriveDocumentTitle('')).toBe('AI 生成文档');
    expect(deriveDocumentTitle('   \n\n')).toBe('AI 生成文档');
  });

  it('标题超过 30 字时截断', () => {
    const title = deriveDocumentTitle('很长的标题'.repeat(20));
    expect(title).toHaveLength(30);
  });
});
