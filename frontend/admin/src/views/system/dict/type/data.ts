import type { VxeGridProps } from 'vxe-table';

import { h } from 'vue';

/**
 * 左栏为「类型导航」，宽度受限，只保留可识别的最小列集合：
 * checkbox（批量删除）+ 名称/类型码（合并两行展示）+ 操作。
 * 备注、创建时间、独立类型列均下线，需要时在编辑弹窗内查看。
 */
export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 40 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.dict.type.name',
    field: 'dictName',
    minWidth: 160,
    slots: {
      default: ({ row }) => [
        h(
          'div',
          {
            class: 'truncate font-medium',
            title: row.dictName ?? '',
          },
          row.dictName || '-',
        ),
        h(
          'div',
          {
            class: 'text-muted-foreground truncate text-xs',
            title: row.dictType ?? '',
          },
          row.dictType || '',
        ),
      ],
    },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 100,
  },
];
