import type { AiPendingAction } from '@mud/contracts/ai';

import { describe, expect, it } from 'vitest';

import {
  formatPendingValue,
  pendingCompleteRows,
  pendingStartRows,
} from '../pending-actions.js';

function action(details?: unknown): AiPendingAction {
  return {
    actionKind: 'workflow_start',
    detailsJson: details === undefined ? null : JSON.stringify(details),
    format: '',
    id: 'a1',
    summary: '摘要',
    title: '标题',
  };
}

describe('formatPendingValue', () => {
  it('空值统一占位，基础类型原样输出', () => {
    expect(formatPendingValue(null)).toBe('—');
    expect(formatPendingValue(undefined)).toBe('—');
    expect(formatPendingValue('文本')).toBe('文本');
    expect(formatPendingValue(128.5)).toBe('128.5');
    expect(formatPendingValue(false)).toBe('false');
  });

  it('对象走 JSON 快照，循环引用降级为字符串', () => {
    expect(formatPendingValue({ a: 1 })).toBe('{"a":1}');
    const circular: Record<string, unknown> = {};
    circular.self = circular;
    expect(formatPendingValue(circular)).toBe('[object Object]');
  });
});

describe('pendingStartRows', () => {
  it('按出处顺序排列后补未声明变量', () => {
    const rows = pendingStartRows(
      action({
        variableSources: [{ field: 'amount', quote: '一百二十八块五' }],
        variables: { amount: 128.5, reason: '差旅' },
      }),
    );
    expect(rows).toEqual([
      { field: 'amount', quote: '一百二十八块五', value: '128.5' },
      { field: 'reason', quote: '', value: '差旅' },
    ]);
  });

  it('无出处或损坏 JSON 时返回空行', () => {
    expect(pendingStartRows(action({ variables: { a: 1 } }))).toEqual([
      { field: 'a', quote: '', value: '1' },
    ]);
    const broken = action();
    broken.detailsJson = '{不是合法 JSON';
    expect(pendingStartRows(broken)).toEqual([]);
    expect(pendingStartRows(action())).toEqual([]);
  });
});

describe('pendingCompleteRows', () => {
  it('动作固定首行，意见与目标节点缺省不占位', () => {
    const rows = pendingCompleteRows(
      action({ action: 'REJECT', actionLabel: '退回', comment: '重填' }),
    );
    expect(rows).toEqual([
      { field: '动作', quote: '', value: '退回' },
      { field: '意见', quote: '', value: '重填' },
    ]);
  });

  it('缺少展示文案时回退原始动作，损坏 JSON 返回空行', () => {
    expect(
      pendingCompleteRows(action({ action: 'PASS', actionLabel: '' })),
    ).toEqual([{ field: '动作', quote: '', value: 'PASS' }]);
    const broken = action();
    broken.detailsJson = '{坏数据';
    expect(pendingCompleteRows(broken)).toEqual([]);
  });
});
