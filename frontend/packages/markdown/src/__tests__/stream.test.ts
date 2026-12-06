import { describe, expect, it } from 'vitest';

import {
  hasUnclosedFence,
  normalizeStreamingMarkdown,
} from '../core/stream.js';

describe('流式文本归一化', () => {
  it('统一换行并去掉 NUL 字符', () => {
    expect(normalizeStreamingMarkdown('a\r\nb\rc\u0000d')).toBe('a\nb\ncd');
  });

  it('识别未闭合围栏并补齐结束标记', () => {
    expect(hasUnclosedFence('```js\nconst a = 1;')).toBe(true);
    expect(hasUnclosedFence('```js\nconst a = 1;\n```')).toBe(false);
    expect(normalizeStreamingMarkdown('```js\nconst a = 1;')).toBe(
      '```js\nconst a = 1;\n```',
    );
  });

  it('普通文本不受影响', () => {
    expect(normalizeStreamingMarkdown('普通文本')).toBe('普通文本');
  });
});
