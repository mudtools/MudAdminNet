import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  rankStartableDefinitions,
  readWorkflowStartUsage,
  recordWorkflowStartUsage,
  workflowStartUsageKey,
} from '../start-history';

afterEach(() => {
  localStorage.clear();
  vi.restoreAllMocks();
});

describe('发起流程本地使用记录', () => {
  it('按 namespace 隔离并忽略损坏数据', () => {
    localStorage.setItem(workflowStartUsageKey('biz'), '{broken');
    localStorage.setItem(
      workflowStartUsageKey('admin'),
      JSON.stringify({ '9007199254740993': { count: 2, lastAt: 10 } }),
    );

    expect(readWorkflowStartUsage('biz')).toEqual({});
    expect(readWorkflowStartUsage('admin')).toEqual({
      '9007199254740993': { count: 2, lastAt: 10 },
    });
  });

  it('记录发起次数并保持雪花 ID 字符串键', () => {
    vi.spyOn(Date, 'now').mockReturnValue(1234);
    recordWorkflowStartUsage('biz', '9007199254740993');
    const usage = recordWorkflowStartUsage('biz', '9007199254740993');

    expect(usage['9007199254740993']).toEqual({ count: 2, lastAt: 1234 });
    expect(readWorkflowStartUsage('biz')).toEqual(usage);
  });

  it('先按使用次数、再按最近时间排序且限制数量', () => {
    const items = ['a', 'b', 'c', 'd'].map((id) => ({
      definitionId: id,
      formType: 0,
    }));
    const ranked = rankStartableDefinitions(
      items,
      {
        a: { count: 1, lastAt: 100 },
        b: { count: 3, lastAt: 10 },
        c: { count: 3, lastAt: 20 },
      },
      2,
    );

    expect(ranked.map((item) => item.definitionId)).toEqual(['c', 'b']);
  });
});
