import { describe, expect, it } from 'vitest';

import { serializeQueryParams } from '../query';

describe('serializeQueryParams', () => {
  it('嵌套 params 展开为 params[beginTime]（与后端 [FromQuery(Name="params[beginTime]")] 对齐）', () => {
    const query = serializeQueryParams({
      params: { beginTime: '2026-01-01', endTime: '2026-01-02' },
    });

    expect(query).toBe(
      'params%5BbeginTime%5D=2026-01-01&params%5BendTime%5D=2026-01-02',
    );
  });

  it('数组按重复键展开（与后端 long[] 绑定对齐）', () => {
    expect(serializeQueryParams({ businessTypes: [1, 2, 3] })).toBe(
      'businessTypes=1&businessTypes=2&businessTypes=3',
    );
  });

  it('跳过 undefined，保留空串与中文', () => {
    expect(serializeQueryParams({ a: undefined, b: '', c: '张三' })).toBe(
      'b=&c=%E5%BC%A0%E4%B8%89',
    );
  });

  it('扁平字段与嵌套字段可共存', () => {
    const query = serializeQueryParams({
      userName: 'admin',
      params: { beginTime: '2026-01-01' },
    });

    expect(query).toContain('userName=admin');
    expect(query).toContain('params%5BbeginTime%5D=2026-01-01');
  });
});
