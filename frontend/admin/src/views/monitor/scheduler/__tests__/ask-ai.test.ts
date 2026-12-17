import type { JobInfo } from '@/api/monitor/job/model';
import type { JobLog } from '@/api/monitor/joblog/model';

import { describe, expect, it } from 'vitest';

import { aiChatRoute, buildJobAskPrompt, buildLogAskPrompt } from '../ask-ai';

function jobRow(overrides: Partial<JobInfo> = {}): JobInfo {
  return {
    executor: 'jobLogClean',
    group: 'mudadmin',
    manageable: true,
    maxRetryTimes: 3,
    name: 'custom-515',
    paused: false,
    registered: true,
    retryInterval: 5,
    scheduled: true,
    triggerType: 'cron',
    ...overrides,
  };
}

function logRow(overrides: Partial<JobLog> = {}): JobLog {
  return {
    costTime: 120,
    exceptionInfo: '',
    executorName: 'jobLogClean',
    jobGroup: 'mudadmin',
    jobLogId: '9001',
    jobMessage: '清理完成',
    jobName: 'custom-515',
    jobParams: '{}',
    startTime: '2026-12-15 02:30:00',
    status: '1',
    stopTime: '2026-12-15 02:30:01',
    ...overrides,
  };
}

describe('scheduler ask-ai', () => {
  it('任务上下文携带展示名、执行器与分组，并约束先诊断后提案', () => {
    const prompt = buildJobAskPrompt(jobRow({ displayName: '每日清理日志' }));
    expect(prompt).toContain('每日清理日志');
    expect(prompt).toContain('jobLogClean');
    expect(prompt).toContain('mudadmin');
    expect(prompt).toContain('等待我确认');
  });

  it('日志上下文绑定 jobLogId 与任务名，供 AI 拉取单次执行详情', () => {
    const prompt = buildLogAskPrompt(logRow());
    expect(prompt).toContain('9001');
    expect(prompt).toContain('custom-515');
    expect(prompt).toContain('不要臆造');
  });

  it('日志上下文在缺失展示名时回退任务名', () => {
    const prompt = buildLogAskPrompt(
      logRow({ jobDisplayName: null, jobName: 'jobDataSync' }),
    );
    expect(prompt).toContain('jobDataSync');
  });

  it('深链固定指向 AI 对话页并携带预置草稿', () => {
    expect(aiChatRoute('你好')).toEqual({
      path: '/assistant',
      query: { prompt: '你好' },
    });
  });
});
