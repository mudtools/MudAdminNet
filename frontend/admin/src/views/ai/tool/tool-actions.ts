import type { AiToolItem } from '@/api/ai/tool/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { activeRoleCount } from './tool-filter';

export type ToolTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

export interface ToolActionHandlers {
  canEdit: boolean;
  onConfigure: (item: AiToolItem) => void;
  t: ToolTranslator;
}

/**
 * 工具动作单一来源：卡片与表格共用。
 * 内置工具与无写权限时不产生任何动作（内置卡不渲染授权按钮，表格操作格显示占位符）。
 */
export function createToolActions(
  item: AiToolItem,
  handlers: ToolActionHandlers,
): CardActionItem[] {
  const { canEdit, onConfigure, t } = handlers;
  const grantNow = item.requiresGrant && activeRoleCount(item) === 0;
  return [
    {
      hidden: !canEdit || !item.requiresGrant,
      key: 'configure',
      label: grantNow
        ? t('pages.ai.tool.card.grantNow')
        : t('pages.ai.tool.card.configureGrant'),
      onClick: () => onConfigure(item),
    },
  ];
}

export function hasVisibleToolActions(actions: CardActionItem[]): boolean {
  return actions.some((item) => !item.hidden);
}
