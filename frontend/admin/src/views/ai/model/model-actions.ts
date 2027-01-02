import type { AiModel } from '@/api/ai/model/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

import { YesNo } from '@mud/foundation';

export type ModelTranslator = (
  key: string,
  params?: Record<string, number | string>,
) => string;

export interface ModelActionHandlers {
  canEdit: boolean;
  canRemove: boolean;
  onDelete: (row: AiModel) => Promise<void> | void;
  onEdit: (row: AiModel) => void;
  onSetDefault: (row: AiModel) => Promise<void> | void;
  onTest: (row: AiModel) => Promise<void> | void;
  t: ModelTranslator;
}

/** 卡片与表格共用同一份模型行内动作（顺序即平铺优先级） */
export function createModelActions(
  row: AiModel,
  handlers: ModelActionHandlers,
): CardActionItem[] {
  const isDefault = row.isDefault === YesNo.Yes;
  const { t } = handlers;
  return [
    {
      hidden: !handlers.canEdit,
      key: 'edit',
      label: t('pages.common.edit'),
      onClick: () => handlers.onEdit(row),
    },
    {
      disabled: isDefault,
      hidden: !handlers.canEdit,
      key: 'setDefault',
      label: t('pages.ai.model.setDefault'),
      onClick: () => handlers.onSetDefault(row),
    },
    {
      hidden: !handlers.canEdit,
      key: 'test',
      label: t('pages.ai.model.test'),
      onClick: () => handlers.onTest(row),
    },
    {
      confirmContent: t('pages.ai.model.deleteConfirm', {
        name: row.displayName,
      }),
      confirmTitle: t('pages.common.deleteConfirm'),
      danger: true,
      disabled: isDefault,
      hidden: !handlers.canRemove,
      key: 'delete',
      label: t('pages.common.delete'),
      onClick: () => handlers.onDelete(row),
    },
  ];
}
