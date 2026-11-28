import { describe, expect, it } from 'vitest';

import { readBusinessId, withoutBusinessId } from './route-query';

describe('请假详情路由参数', () => {
  it('只接受单个非空业务主键', () => {
    expect(readBusinessId('leave:12')).toBe('leave:12');
    expect(readBusinessId('')).toBeUndefined();
    expect(readBusinessId(['leave:12', 'leave:13'])).toBeUndefined();
    expect(readBusinessId(null)).toBeUndefined();
  });

  it('关闭详情时保留其他查询参数且不修改原对象', () => {
    const query = {
      applyCode: 'QJ-001',
      businessId: 'leave:12',
      page: '2',
    };

    expect(withoutBusinessId(query)).toEqual({
      applyCode: 'QJ-001',
      page: '2',
    });
    expect(query.businessId).toBe('leave:12');
  });
});
