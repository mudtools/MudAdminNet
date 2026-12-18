import type { VxeGridProps } from 'vxe-table';

import { h } from 'vue';

import { $t } from '@/locales';
import { SafetyCertificateOutlined, TagsOutlined } from '@antdv-next/icons';
import { isRegisteredDictType } from '@mud/foundation';

/**
 * 左栏为「类型导航」，宽度受限，只保留可识别的最小列集合：
 * checkbox（批量删除）+ 名称/类型码（合并两行展示）+ 操作。
 * 序号列在导航场景无业务价值，已移除；图标区分协议内置与自定义类型，右侧徽标展示该类型的数据条数。
 */
export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 40 },
  {
    title: 'pages.system.dict.type.name',
    field: 'dictName',
    // 全局默认列居中，名称/类型码双行内容左对齐更易扫读
    align: 'left',
    minWidth: 120,
    slots: {
      default: ({ row }) => {
        const registered = isRegisteredDictType(row.dictType ?? '');
        const count = row.dataCount ?? 0;
        return h('div', { class: 'flex min-w-0 items-center gap-1.5' }, [
          h(registered ? SafetyCertificateOutlined : TagsOutlined, {
            class: registered
              ? 'text-primary shrink-0 text-sm'
              : 'text-muted-foreground shrink-0 text-sm',
            title: registered
              ? $t('pages.system.dict.type.registeredTypeTooltip')
              : $t('pages.system.dict.type.customTypeTooltip'),
          }),
          h('div', { class: 'flex min-w-0 flex-1 flex-col gap-0.5' }, [
            h(
              'span',
              {
                class: 'min-w-0 truncate font-medium',
                title: row.dictName ?? '',
              },
              row.dictName || '-',
            ),
            h('div', { class: 'flex min-w-0' }, [
              h(
                'code',
                {
                  class:
                    'text-muted-foreground bg-muted truncate rounded px-1 py-px font-mono text-xs',
                  title: row.dictType ?? '',
                },
                row.dictType || '',
              ),
            ]),
          ]),
          h(
            'span',
            {
              class: [
                'inline-flex h-5 min-w-5 shrink-0 items-center justify-center rounded px-1.5 text-[11px] leading-none font-medium tabular-nums',
                count > 0
                  ? 'bg-primary/10 text-primary'
                  : 'bg-muted text-muted-foreground opacity-60',
              ],
              title: $t('pages.system.dict.type.dataCountTooltip'),
            },
            String(count),
          ),
        ]);
      },
    },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 120,
  },
];
