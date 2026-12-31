import { describe, expect, it } from 'vitest';

import {
  findUnclosedFence,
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

  it('mermaid 围栏不自动补齐，只暴露信息与起始行', () => {
    const source = '前置说明\n\n```mermaid\nflowchart TD\n  A --> B';
    expect(findUnclosedFence(source)).toEqual({
      info: 'mermaid',
      line: 2,
      marker: '```',
    });
    expect(normalizeStreamingMarkdown(source)).toBe(source);
  });

  it('关闭围栏必须同字符且不短于打开围栏', () => {
    expect(findUnclosedFence('````ts\nconst a = 1;\n```')).not.toBeNull();
    expect(findUnclosedFence('````ts\nconst a = 1;\n````')).toBeNull();
    expect(findUnclosedFence('~~~md\ntext')).toMatchObject({
      info: 'md',
      marker: '~~~',
    });
  });

  it('多个围栏只返回最后一个未闭合项，关闭行带内容不算闭合', () => {
    expect(findUnclosedFence('```js\n1;\n```\n\n```ts\nconst a = 1;')).toEqual({
      info: 'ts',
      line: 4,
      marker: '```',
    });
    expect(findUnclosedFence('```js\n1;\n``` 注释')).not.toBeNull();
    expect(findUnclosedFence('```js\n1;')).not.toBeNull();
    expect(findUnclosedFence('~~~md\ntext\n```')).not.toBeNull();
    expect(findUnclosedFence('~~~md\ntext\n~~~~')).toBeNull();
  });

  it('空输入与仅换行不抛错', () => {
    expect(findUnclosedFence('')).toBeNull();
    expect(hasUnclosedFence('\n')).toBe(false);
    expect(normalizeStreamingMarkdown('')).toBe('');
    expect(normalizeStreamingMarkdown('\r\n')).toBe('\n');
  });
});
