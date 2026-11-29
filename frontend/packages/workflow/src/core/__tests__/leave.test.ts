import type { LeaveVO } from '../runtime-types.js';

import { describe, expect, it } from 'vitest';

import {
  buildLeaveStartRequest,
  calculateLeaveDays,
  parseLeaveId,
  toLeaveBusinessId,
} from '../leave.js';

describe('共享请假纯函数', () => {
  it('业务 ID 在请假模块与工作流之间保持可逆约定', () => {
    expect(toLeaveBusinessId(12)).toBe('leave:12');
    expect(parseLeaveId('leave:12')).toBe('12');
    expect(parseLeaveId('leave:0')).toBeNull();
    expect(parseLeaveId('other:12')).toBeNull();
  });

  it('按包含首尾的日历天数计算，不受时区影响', () => {
    expect(calculateLeaveDays('2026-03-07', '2026-03-10')).toBe(4);
    expect(calculateLeaveDays('2024-02-28', '2024-03-01')).toBe(3);
    expect(calculateLeaveDays('2026-03-10', '2026-03-10')).toBe(1);
    expect(calculateLeaveDays('2026-02-30', '2026-03-01')).toBeNull();
    expect(calculateLeaveDays('2026-03-10', '2026-03-09')).toBeNull();
  });

  it('发起请求绑定精确流程定义与设计修订号', () => {
    const leave: LeaveVO = {
      applyCode: 'QJ001',
      endDate: '2026-03-10',
      id: 12,
      leaveDays: 4,
      leaveType: '3',
      startDate: '2026-03-07',
    };
    expect(
      buildLeaveStartRequest(leave, {
        definitionId: '1761400000000011500',
        designRevision: '7',
        flowCode: 'demo_leave',
      }),
    ).toEqual({
      businessCode: 'QJ001',
      businessId: 'leave:12',
      businessTitle: '请假申请 2026-03-07~2026-03-10',
      definitionId: '1761400000000011500',
      expectedRevision: '7',
      flowCode: 'demo_leave',
      variables: { leaveDays: 4, leaveType: '3' },
    });
  });

  it('发起中心传入 definitionId 时优先使用字符串定义 ID', () => {
    const leave: LeaveVO = {
      endDate: '2026-03-10',
      id: 12,
      leaveDays: 4,
      leaveType: '3',
      startDate: '2026-03-07',
    };
    expect(buildLeaveStartRequest(leave, '9007199254740992')).toEqual({
      businessId: 'leave:12',
      businessTitle: '请假申请 2026-03-07~2026-03-10',
      definitionId: '9007199254740992',
      variables: { leaveDays: 4, leaveType: '3' },
    });
    expect(buildLeaveStartRequest(leave, '  ')).toMatchObject({
      flowCode: 'demo_leave',
    });
  });
});
