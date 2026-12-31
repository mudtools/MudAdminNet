import type { JobInfo } from '@/api/monitor/job/model';

import { describe, expect, it } from 'vitest';

import { filterJobs, jobMatchesStatus } from '../shared';

function job(overrides: Partial<JobInfo>): JobInfo {
  return {
    description: '',
    displayName: '',
    executor: 'demo',
    group: 'SYSTEM',
    manageable: true,
    name: 'job-a',
    paused: false,
    registered: true,
    scheduled: true,
    source: 'system',
    triggerState: 'NORMAL',
    ...overrides,
  } as JobInfo;
}

describe('调度任务客户端筛选', () => {
  it('关键词匹配任务名、展示名与说明', () => {
    const rows = [
      job({
        description: '清理临时文件',
        displayName: '临时清理',
        name: 'tmp-clean',
      }),
      job({
        description: '同步订单',
        displayName: '订单同步',
        name: 'order-sync',
      }),
    ];

    expect(filterJobs(rows, { keyword: 'tmp' }).map((row) => row.name)).toEqual(
      ['tmp-clean'],
    );
    expect(
      filterJobs(rows, { keyword: '订单' }).map((row) => row.name),
    ).toEqual(['order-sync']);
    expect(
      filterJobs(rows, { keyword: '临时文件' }).map((row) => row.name),
    ).toEqual(['tmp-clean']);
  });

  it('分组精确匹配', () => {
    const rows = [
      job({ group: 'SYSTEM', name: 'a' }),
      job({ group: 'DEFAULT', name: 'b' }),
    ];

    expect(
      filterJobs(rows, { group: 'DEFAULT' }).map((row) => row.name),
    ).toEqual(['b']);
  });

  it('状态按列表展示口径筛选', () => {
    const rows = [
      job({ name: 'running' }),
      job({ name: 'paused', paused: true }),
      job({ name: 'paused-blocked', paused: true, triggerState: 'BLOCKED' }),
      job({ name: 'manual', scheduled: false }),
      job({ name: 'unregistered', registered: false }),
      job({ name: 'error', triggerState: 'ERROR' }),
      job({ name: 'blocked', triggerState: 'BLOCKED' }),
      job({ name: 'complete', triggerState: 'COMPLETE' }),
    ];

    expect(
      filterJobs(rows, { status: 'running' }).map((row) => row.name),
    ).toEqual(['running']);
    expect(
      filterJobs(rows, { status: 'paused' }).map((row) => row.name),
    ).toEqual(['paused']);
    expect(
      filterJobs(rows, { status: 'manualOnly' }).map((row) => row.name),
    ).toEqual(['manual']);
    expect(
      filterJobs(rows, { status: 'unregistered' }).map((row) => row.name),
    ).toEqual(['unregistered']);
    expect(
      filterJobs(rows, { status: 'error' }).map((row) => row.name),
    ).toEqual(['error']);
    expect(
      filterJobs(rows, { status: 'blocked' }).map((row) => row.name),
    ).toEqual(['paused-blocked', 'blocked']);
    expect(
      filterJobs(rows, { status: 'complete' }).map((row) => row.name),
    ).toEqual(['complete']);
    expect(filterJobs(rows, {}).map((row) => row.name)).toHaveLength(8);
  });

  it('组合筛选同时生效', () => {
    const rows = [
      job({ group: 'SYSTEM', name: 'alpha', paused: true }),
      job({ group: 'DEFAULT', name: 'alpha-two', paused: true }),
      job({ group: 'SYSTEM', name: 'beta' }),
    ];

    expect(
      filterJobs(rows, {
        group: 'SYSTEM',
        keyword: 'alpha',
        status: 'paused',
      }).map((row) => row.name),
    ).toEqual(['alpha']);
  });

  it('未传状态时不限制', () => {
    expect(jobMatchesStatus(job({}), undefined)).toBe(true);
  });
});
