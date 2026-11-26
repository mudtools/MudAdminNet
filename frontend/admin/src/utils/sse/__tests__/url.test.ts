import { describe, expect, it } from 'vitest';

import { buildSseUrl } from '../url';

describe('buildSseUrl', () => {
  it('相对基地址拼接 clientid 与 connectionId', () => {
    const url = buildSseUrl({
      apiURL: '/dev-api',
      clientId: 'cid',
      connectionId: 'conn-1',
    });

    expect(url).toBe(
      '/dev-api/resource/message?clientid=cid&connectionId=conn-1',
    );
  });

  it('绝对基地址且带尾部斜杠时不产生双斜杠', () => {
    const url = buildSseUrl({
      apiURL: 'http://127.0.0.1:5000/',
      clientId: 'cid',
      connectionId: 'conn-1',
    });

    expect(url).toBe(
      'http://127.0.0.1:5000/resource/message?clientid=cid&connectionId=conn-1',
    );
  });

  it('缺少可选参数时省略对应查询串', () => {
    expect(buildSseUrl({ apiURL: '/dev-api' })).toBe(
      '/dev-api/resource/message',
    );
    expect(buildSseUrl({ apiURL: 'http://a', clientId: 'cid' })).toBe(
      'http://a/resource/message?clientid=cid',
    );
  });

  it('访问令牌绝不进入 URL', () => {
    const url = buildSseUrl({ apiURL: '/dev-api', clientId: 'cid' });

    expect(url).not.toContain('Authorization');
    expect(url).not.toContain('Bearer');
  });

  it('支持覆盖端点路径', () => {
    expect(buildSseUrl({ apiURL: '', path: '/custom/sse' })).toBe(
      '/custom/sse',
    );
  });
});
