import type { OperationLog } from '@/api/monitor/operlog/model';

import { describe, expect, it } from 'vitest';

import { renderOperation, renderTarget } from '../data';

function log(partial: Partial<OperationLog>): OperationLog {
  return { title: '', ...partial } as OperationLog;
}

describe('操作日志列渲染（operlog-remediation-plan §4.6）', () => {
  it('「操作」列拼接模块与动作', () => {
    expect(
      renderOperation(log({ title: '用户管理', action: '重置密码' })),
    ).toBe('用户管理 · 重置密码');
  });

  it('动作缺失时只显示模块', () => {
    expect(renderOperation(log({ title: '用户管理' }))).toBe('用户管理');
    expect(renderOperation(log({ title: '' }))).toBe('-');
  });

  it('「操作对象」列拼接类型与标识', () => {
    expect(renderTarget(log({ targetType: '用户', targetId: '9' }))).toBe(
      '用户:9',
    );
    expect(renderTarget(log({ targetType: '用户' }))).toBe('用户');
    expect(renderTarget(log({ targetId: '9' }))).toBe('9');
    expect(renderTarget(log({}))).toBe('-');
  });
});
