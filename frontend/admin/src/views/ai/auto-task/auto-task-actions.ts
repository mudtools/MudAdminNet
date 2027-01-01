import type { AiAutoTask } from '@mud/contracts/ai';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { canTriggerAutoTask, AUTO_TASK_MESSAGE_NS as NS } from './auto-task';

export type AutoTaskTranslator = (
  key: string,
  params?: Record<string, number | string>,
) => string;

export interface AutoTaskActionHandlers {
  /** `ai:auto-task:manage` */
  canManage: boolean;
  /** `ai:agent-run:list` */
  canViewRuns: boolean;
  onDelete: (row: AiAutoTask) => Promise<void> | void;
  onEdit: (row: AiAutoTask) => void;
  onToggle: (row: AiAutoTask) => Promise<void> | void;
  onTrigger: (row: AiAutoTask) => Promise<void> | void;
  onViewRuns: (row: AiAutoTask) => void;
  t: AutoTaskTranslator;
}

/** 卡片与表格共用同一份自动任务行内动作（顺序即平铺优先级） */
export function createAutoTaskActions(
  row: AiAutoTask,
  handlers: AutoTaskActionHandlers,
): CardActionItem[] {
  const { t } = handlers;
  return [
    {
      hidden: !handlers.canManage,
      key: 'edit',
      label: t(`${NS}.actionEdit`),
      onClick: () => handlers.onEdit(row),
    },
    {
      hidden: !handlers.canManage || row.triggerType === 'manual',
      key: 'toggle',
      label: row.paused ? t(`${NS}.actionResume`) : t(`${NS}.actionPause`),
      onClick: () => handlers.onToggle(row),
    },
    {
      hidden: !handlers.canManage || !canTriggerAutoTask(row),
      key: 'trigger',
      label: t(`${NS}.actionTrigger`),
      onClick: () => handlers.onTrigger(row),
    },
    {
      hidden: !handlers.canViewRuns,
      key: 'viewRuns',
      label: t(`${NS}.actionViewRuns`),
      onClick: () => handlers.onViewRuns(row),
    },
    {
      confirmContent: t(`${NS}.deleteConfirm`, { name: row.jobName }),
      confirmTitle: t('pages.common.tip'),
      danger: true,
      hidden: !handlers.canManage,
      key: 'delete',
      label: t(`${NS}.actionDelete`),
      onClick: () => handlers.onDelete(row),
    },
  ];
}
