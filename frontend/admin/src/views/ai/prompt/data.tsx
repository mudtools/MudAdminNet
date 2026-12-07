import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { dateCell } from '@mud/foundation';
import { Tag, Tooltip } from 'antdv-next';

/**
 * 按 promptKey 归类图标：卡片视图里同类提示词一眼可辨。
 * 仅按语义前缀做视觉分组，不参与任何业务判断（未命中统一用笔记本图标）。
 */
export function promptIcon(promptKey?: null | string) {
  const key = (promptKey ?? '').toLowerCase();
  if (key.startsWith('rag') || key.includes('knowledge')) {
    return 'lucide:book-open-text';
  }
  if (key.startsWith('document') || key.startsWith('doc')) {
    return 'lucide:file-text';
  }
  if (key.startsWith('query') || key.includes('rewrite')) {
    return 'lucide:git-branch';
  }
  if (key.startsWith('system')) {
    return 'lucide:settings-2';
  }
  return 'lucide:notebook-pen';
}

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.ai.prompt.promptKey',
    field: 'promptKey',
    width: 240,
    showOverflow: true,
    slots: {
      default: ({ row }) => (
        <div class="flex min-w-0 items-center gap-1.5">
          <span class="truncate font-mono text-xs" title={row.promptKey}>
            {row.promptKey}
          </span>
          {row.isSlot ? (
            <Tooltip title={$t('pages.ai.prompt.slotNotice')}>
              <Tag color="processing">{$t('pages.ai.prompt.slotTag')}</Tag>
            </Tooltip>
          ) : null}
        </div>
      ),
    },
  },
  {
    title: 'pages.ai.prompt.name',
    field: 'name',
    width: 180,
    showOverflow: true,
  },
  {
    title: 'pages.ai.prompt.content',
    field: 'content',
    minWidth: 240,
    showOverflow: true,
  },
  {
    title: 'pages.ai.prompt.referenceColumn',
    field: 'referenceDraft',
    width: 120,
    align: 'center',
    slots: {
      default: ({ row }) => {
        const draft = row.referenceDraft ?? 0;
        const published = row.referencePublished ?? 0;
        if (draft + published === 0) {
          return (
            <span class="text-muted-foreground text-xs">
              {$t('pages.ai.prompt.referenceNone')}
            </span>
          );
        }
        return (
          <Tooltip
            title={$t('pages.ai.prompt.referenceTooltip', { draft, published })}
          >
            <Tag color={draft > 0 ? 'orange' : 'default'}>
              {$t('pages.ai.prompt.referenceSummary', {
                count: draft + published,
              })}
            </Tag>
          </Tooltip>
        );
      },
    },
  },
  {
    title: 'pages.ai.prompt.version',
    field: 'version',
    width: 90,
    align: 'center',
    slots: {
      default: ({ row }) => <Tag color="blue">v{row.version ?? 1}</Tag>,
    },
  },
  {
    title: 'pages.ai.prompt.remark',
    field: 'remark',
    width: 180,
    showOverflow: true,
  },
  {
    title: 'pages.ai.prompt.updateTime',
    field: 'updateTime',
    width: 180,
    formatter: dateCell,
  },
  {
    title: 'pages.common.action',
    field: 'action',
    fixed: 'right',
    width: 200,
    resizable: false,
    slots: { default: 'action' },
  },
];
