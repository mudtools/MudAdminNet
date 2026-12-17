import type { JobInfo } from '@/api/monitor/job/model';
import type { JobLog } from '@/api/monitor/joblog/model';

import { $t } from '@/locales';

/**
 * 调度中心「问 AI」深链（docs/PRD/调度中心AI工具完善方案.md P2）：
 * 把当前任务/日志事实带进 AI 对话页，由 AI 用调度诊断工具继续分析。
 */

/** AI 对话页路由（菜单「AI 对话」为根级菜单，路径 /assistant） */
export const AI_CHAT_PATH = '/assistant';

/** 任务行上下文：给出身份信息与建议动作，不代替模型调用工具 */
export function buildJobAskPrompt(row: JobInfo): string {
  const name = row.displayName ?? row.name;
  return $t('pages.monitor.scheduler.job.askAiPrompt', {
    executor: row.executor,
    group: row.group,
    name,
  });
}

/** 日志行上下文：绑定 jobLogId，便于 AI 拉取单次执行详情与异常全文 */
export function buildLogAskPrompt(row: JobLog): string {
  const name = row.jobDisplayName ?? row.jobName;
  return $t('pages.monitor.scheduler.log.askAiPrompt', {
    jobLogId: row.jobLogId,
    name,
    startTime: row.startTime,
    status: row.status,
  });
}

/** 深链定位：query.prompt 由 AI 对话页读为草稿预置内容 */
export function aiChatRoute(prompt: string) {
  return { path: AI_CHAT_PATH, query: { prompt } };
}
