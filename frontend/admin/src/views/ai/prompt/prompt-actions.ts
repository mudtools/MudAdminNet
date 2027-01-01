import type { AiPrompt } from '@/api/ai/prompt/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

export type PromptTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

export interface PromptActionHandlers {
  canEdit: boolean;
  canRemove: boolean;
  onDelete: (row: AiPrompt) => Promise<void> | void;
  onDetail: (row: AiPrompt) => void;
  onEdit: (row: AiPrompt) => void;
  t: PromptTranslator;
}

/** 卡片与表格共用同一份提示词行内动作（顺序即平铺优先级） */
export function createPromptActions(
  row: AiPrompt,
  handlers: PromptActionHandlers,
): CardActionItem[] {
  const { t } = handlers;
  const publishedTip =
    (row.referencePublished ?? 0) > 0
      ? t('pages.ai.prompt.deletePublishedTip')
      : '';
  return [
    {
      key: 'detail',
      label: t('pages.ai.prompt.detailOpen'),
      onClick: () => handlers.onDetail(row),
    },
    {
      hidden: !handlers.canEdit,
      key: 'edit',
      label: t('pages.common.edit'),
      onClick: () => handlers.onEdit(row),
    },
    {
      confirmContent: `${t('pages.ai.prompt.deleteConfirm')}${publishedTip}`,
      confirmTitle: t('pages.ai.prompt.deleteTitle'),
      danger: true,
      hidden: !handlers.canRemove || Boolean(row.isSystemPrompt),
      key: 'delete',
      label: t('pages.common.delete'),
      onClick: () => handlers.onDelete(row),
    },
  ];
}
