import type { HttpResponse, RequestConfig } from '../index.js';

import { describe, expect, expectTypeOf, it } from 'vitest';

import { BusinessException } from '../index.js';

describe('HTTP 契约', () => {
  it('业务异常兼容两参构造并保存可选稳定错误码', () => {
    const legacy = new BusinessException(400, '参数错误');
    const business = new BusinessException(409, '任务已过期', 'TASK_STALE');

    expect(legacy.code).toBe(400);
    expect(legacy.errorCode).toBeUndefined();
    expect(business).toMatchObject({
      code: 409,
      errorCode: 'TASK_STALE',
      message: '任务已过期',
    });
  });

  it('响应与请求配置公开 errorCode 和跳过全局 401 开关', () => {
    const response: HttpResponse<{ id: string }> = {
      code: 200,
      data: { id: '1' },
      errorCode: 'TASK_STALE',
      msg: '失败',
    };
    const config: RequestConfig = { skipUnauthorizedHandler: true };

    expectTypeOf(response.errorCode).toEqualTypeOf<string | undefined>();
    expectTypeOf(config.skipUnauthorizedHandler).toEqualTypeOf<
      boolean | undefined
    >();
    expect(response.errorCode).toBe('TASK_STALE');
    expect(config.skipUnauthorizedHandler).toBe(true);
  });
});
