import type { AiSkill } from '@/api/ai/skill/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';

export type SkillTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

export interface SkillActionHandlers {
  /** `ai:skill:manage`：无权限时仅保留详情入口 */
  canManage: boolean;
  /** 该行正在执行启停/删除：禁用写动作，避免重复提交 */
  busy: boolean;
  onDelete: (row: AiSkill) => Promise<void> | void;
  onDetail: (row: AiSkill) => void;
  onEdit: (row: AiSkill) => void;
  onToggleStatus: (row: AiSkill) => Promise<void> | void;
  t: SkillTranslator;
}

/** 卡片与表格共用同一份技能行内动作（顺序即平铺优先级） */
export function createSkillActions(
  row: AiSkill,
  handlers: SkillActionHandlers,
): CardActionItem[] {
  const { t } = handlers;
  return [
    {
      key: 'detail',
      label: t('pages.common.info'),
      onClick: () => handlers.onDetail(row),
    },
    {
      disabled: handlers.busy,
      hidden: !handlers.canManage,
      key: 'edit',
      label: t('pages.ai.skill.actionEdit'),
      onClick: () => handlers.onEdit(row),
    },
    {
      disabled: handlers.busy,
      hidden: !handlers.canManage,
      key: 'toggleStatus',
      label:
        row.status === '0'
          ? t('pages.common.disable')
          : t('pages.common.enable'),
      loading: handlers.busy,
      onClick: () => handlers.onToggleStatus(row),
    },
    {
      confirmContent: t('pages.ai.skill.deleteContent', { name: row.name }),
      confirmTitle: t('pages.ai.skill.deleteTitle'),
      danger: true,
      disabled: handlers.busy,
      hidden: !handlers.canManage,
      key: 'delete',
      label: t('pages.common.delete'),
      onClick: () => handlers.onDelete(row),
    },
  ];
}
