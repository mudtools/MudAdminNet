import { describe, expect, it } from 'vitest';

import {
  buildExportRequestConfig,
  EXPORT_TIMEOUT,
  serializeQueryParams,
} from '../query';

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

describe('buildExportRequestConfig', () => {
  it('保留 POST 语义：筛选走 params + paramsSerializer，blob 响应并放宽超时', () => {
    const data = { params: { beginTime: '2026-01-01' }, userIds: [1, 2] };
    const config = buildExportRequestConfig(data);

    expect(config.params).toBe(data);
    expect(config.paramsSerializer).toBe(serializeQueryParams);
    expect(config.responseType).toBe('blob');
    expect(config.timeout).toBe(EXPORT_TIMEOUT);
    expect(config.isReturnNativeResponse).toBe(true);
    expect(config.isTransformResponse).toBe(false);
  });

  it('最终 query 串由 paramsSerializer 展开嵌套对象与重复键数组', () => {
    const { params, paramsSerializer } = buildExportRequestConfig({
      params: { beginTime: '2026-01-01' },
      userIds: [7, 8],
    });

    expect(paramsSerializer(params)).toBe(
      'params%5BbeginTime%5D=2026-01-01&userIds=7&userIds=8',
    );
  });

  it('空筛选对象仍产出合法配置，不携带多余的请求体字段', () => {
    const config = buildExportRequestConfig({});

    expect(config.paramsSerializer({})).toBe('');
    expect(config).not.toHaveProperty('data');
    expect(config.timeout).toBe(EXPORT_TIMEOUT);
  });
});
