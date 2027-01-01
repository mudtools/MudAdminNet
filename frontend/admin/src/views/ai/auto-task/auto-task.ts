import type { AiAutoTask, AiAutoTaskSchedule } from '@mud/contracts/ai';

/** 自动任务 i18n 命名空间（与 pages/ai/agentRun.json 的 autoTask 节点对齐） */
export const AUTO_TASK_MESSAGE_NS = 'pages.ai.agentRun.autoTask';

/** 列表默认分页大小（与共享卡片分页默认值一致） */
export const AUTO_TASK_PAGE_SIZE = 12;

/** Cron 表达式最大长度（与后端 CustomJobConstants.MaxCronExpressionLength 对齐） */
export const AUTO_TASK_CRON_MAX = 100;

/** 表单默认执行时间 */
export const AUTO_TASK_DEFAULT_TIME = '09:00';

/** 翻译函数（由调用方注入，保持纯函数不依赖 i18n 运行时） */
export type AutoTaskTranslator = (
  key: string,
  params?: Record<string, number | string>,
) => string;

/** 列表综合状态（前端派生，不落库、不新增字典） */
export type AutoTaskStatusKey =
  'enabled' | 'executorMissing' | 'manual' | 'paused' | 'pending';

const statusColors: Record<AutoTaskStatusKey, string> = {
  enabled: 'success',
  executorMissing: 'error',
  manual: 'default',
  paused: 'warning',
  pending: 'processing',
};

/** 综合状态 → 语义 Tag 颜色 */
export function autoTaskStatusColor(status: AutoTaskStatusKey): string {
  return statusColors[status];
}

/** 综合状态文案 */
export function autoTaskStatusLabel(
  status: AutoTaskStatusKey,
  t: AutoTaskTranslator,
): string {
  return t(`${AUTO_TASK_MESSAGE_NS}.status.${status}`);
}

/**
 * 状态派生按优先级判定：执行器未开放 → 已暂停 → 仅手动 → 待收敛 → 已启用。
 * 来源为列表 DTO 的 syncState / paused / triggerType。
 */
export function deriveAutoTaskStatus(task: {
  paused: boolean;
  syncState?: null | string;
  triggerType: string;
}): AutoTaskStatusKey {
  if (task.syncState === 'executorMissing') {
    return 'executorMissing';
  }
  if (task.paused) {
    return 'paused';
  }
  if (task.triggerType === 'manual') {
    return 'manual';
  }
  if (task.syncState === 'pending') {
    return 'pending';
  }
  return 'enabled';
}

/** 列表筛选入参（搜索表单提交值） */
export interface AutoTaskFilterValues {
  agentId?: null | string;
  keyword?: null | string;
  status?: null | string;
}

/** 任务清单接口一次性返回全量数据，关键词 / 智能体 / 综合状态在客户端过滤 */
export function filterAutoTasks(
  tasks: AiAutoTask[],
  values: AutoTaskFilterValues,
): AiAutoTask[] {
  const keyword = String(values.keyword ?? '')
    .trim()
    .toLowerCase();
  const agentId = String(values.agentId ?? '').trim();
  const status = String(values.status ?? '').trim();
  return tasks.filter((task) => {
    if (keyword && !task.jobName.toLowerCase().includes(keyword)) {
      return false;
    }
    if (agentId && task.agentId !== agentId) {
      return false;
    }
    if (status && deriveAutoTaskStatus(task) !== status) {
      return false;
    }
    return true;
  });
}

/** 可立即运行：已同步到执行端，且非暂停或为仅手动触发 */
export function canTriggerAutoTask(
  task: Pick<AiAutoTask, 'paused' | 'syncState' | 'triggerType'>,
): boolean {
  return (
    task.syncState === 'synced' &&
    (task.triggerType === 'manual' || !task.paused)
  );
}

/** 最近一次运行的结果摘要，无摘要时回退错误码 */
export function autoTaskLastRunExcerpt(task: AiAutoTask): string {
  return task.lastRun?.resultSummary || task.lastRun?.errorCode || '';
}

/** 星期几文案（weekDay 1=周一 ~ 7=周日） */
export function weekdayLabel(day: number, t: AutoTaskTranslator): string {
  const safe = Number.isInteger(day) && day >= 1 && day <= 7 ? day : 1;
  return t(`${AUTO_TASK_MESSAGE_NS}.weekday.${safe}`);
}

/** 执行计划人话格式化（列表列与摘要句共用） */
export function formatSchedule(
  schedule: AiAutoTaskSchedule | null | undefined,
  t: AutoTaskTranslator,
): string {
  if (!schedule) {
    return '';
  }
  switch (schedule.kind) {
    case 'custom':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.custom`, {
        cron: schedule.customCron ?? '',
      });
    case 'daily':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.daily`, {
        time: schedule.time ?? '',
      });
    case 'manual':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.manual`);
    case 'monthly':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.monthly`, {
        day: schedule.dayOfMonth ?? 1,
        time: schedule.time ?? '',
      });
    case 'weekly':
      return t(`${AUTO_TASK_MESSAGE_NS}.schedule.weekly`, {
        day: weekdayLabel(schedule.weekDay ?? 1, t),
        time: schedule.time ?? '',
      });
    default:
      return schedule.customCron ?? '';
  }
}
