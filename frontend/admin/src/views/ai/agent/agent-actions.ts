import type { AiAgent } from '@/api/ai/agent/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

export type AgentTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

export interface AgentActionHandlers {
  canEdit: boolean;
  canPublish: boolean;
  canQuery: boolean;
  canRemove: boolean;
  onDelete: (row: AiAgent) => Promise<void> | void;
  onEdit: (row: AiAgent) => Promise<void> | void;
  onOrchestrate: (row: AiAgent) => Promise<void> | void;
  onPublish: (row: AiAgent) => Promise<void> | void;
  onToggleStatus: (row: AiAgent) => Promise<void> | void;
  onVersions: (row: AiAgent) => Promise<void> | void;
  t: AgentTranslator;
}

/** 卡片与表格共用同一份智能体行内动作（顺序即平铺优先级） */
export function createAgentActions(
  row: AiAgent,
  handlers: AgentActionHandlers,
): CardActionItem[] {
  const { t } = handlers;
  return [
    {
      hidden: !handlers.canEdit,
      key: 'edit',
      label: t('pages.ai.agent.editConfig'),
      onClick: () => handlers.onEdit(row),
    },
    {
      hidden: !handlers.canEdit,
      key: 'orchestrate',
      label: t('pages.ai.agent.orchestrationAction'),
      onClick: () => handlers.onOrchestrate(row),
    },
    {
      hidden: !handlers.canQuery,
      key: 'versions',
      label: t('pages.ai.agent.versionHistory'),
      onClick: () => handlers.onVersions(row),
    },
    {
      disabled: !row.draftVersionId,
      hidden: !handlers.canPublish,
      key: 'publish',
      label: t('pages.ai.agent.publish'),
      onClick: () => handlers.onPublish(row),
    },
    {
      hidden: !handlers.canEdit,
      key: 'toggleStatus',
      label:
        row.status === '0'
          ? t('pages.ai.agent.disableAction')
          : t('pages.ai.agent.enableAction'),
      onClick: () => handlers.onToggleStatus(row),
    },
    {
      confirmContent: t('pages.ai.agent.deleteConfirm', { name: row.name }),
      confirmTitle: t('pages.ai.agent.deleteTitle'),
      danger: true,
      disabled: row.isBuiltIn,
      hidden: !handlers.canRemove,
      key: 'delete',
      label: t('pages.ai.agent.removeAction'),
      onClick: () => handlers.onDelete(row),
    },
  ];
}
