import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { describe, expect, it } from 'vitest';

import { isRequestNotifiedError } from '../error';

describe('isRequestNotifiedError', () => {
  it('请求层已提示的业务/401/axios 错误不再重复提示', () => {
    expect(isRequestNotifiedError(new BusinessException(500, '失败'))).toBe(
      true,
    );
    expect(isRequestNotifiedError(new UnauthorizedException('未登录'))).toBe(
      true,
    );
    expect(
      isRequestNotifiedError(
        Object.assign(new Error('网络错误'), { isAxiosError: true }),
      ),
    ).toBe(true);
    expect(
      isRequestNotifiedError(
        Object.assign(new Error('取消'), { __CANCEL__: true }),
      ),
    ).toBe(true);
  });

  it('本地异常需要调用方自行提示', () => {
    expect(isRequestNotifiedError(new Error('校验失败'))).toBe(false);
    expect(isRequestNotifiedError('boom')).toBe(false);
    expect(isRequestNotifiedError(null)).toBe(false);
  });
});
