import { describe, expect, it } from 'vitest';

import {
  parseLeaveId,
  readBusinessId,
  toLeaveBusinessId,
  withoutBusinessId,
} from '../route-query';

describe('请假页路由 query', () => {
  it('读取字符串与数组形态的业务主键', () => {
    expect(readBusinessId({ businessId: 'leave:12' })).toBe('leave:12');
    expect(readBusinessId({ businessId: ['leave:13', 'leave:14'] })).toBe(
      'leave:13',
    );
  });

  it('无值或非法形态返回空串', () => {
    expect(readBusinessId({})).toBe('');
    expect(readBusinessId({ businessId: [null] })).toBe('');
  });

  it('清理 businessId 后保留其余 query', () => {
    expect(
      withoutBusinessId({ businessId: 'leave:12', tab: 'waiting' }),
    ).toEqual({ tab: 'waiting' });
  });

  it('仅接受 leave:{正整数}', () => {
    expect(parseLeaveId('leave:12')).toBe('12');
    expect(parseLeaveId('leave:1761400000000012345')).toBe(
      '1761400000000012345',
    );
    expect(parseLeaveId('leave:0')).toBeNull();
    expect(parseLeaveId('12')).toBeNull();
    expect(parseLeaveId('leave:abc')).toBeNull();
    expect(parseLeaveId('other:12')).toBeNull();
  });

  it('生成与解析业务主键应可往返', () => {
    expect(toLeaveBusinessId(12)).toBe('leave:12');
    expect(toLeaveBusinessId('1761400000000012345')).toBe(
      'leave:1761400000000012345',
    );
    expect(parseLeaveId(toLeaveBusinessId(12))).toBe('12');
  });
});
