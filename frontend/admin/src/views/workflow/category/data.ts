import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 70,
    align: 'left',
  },
  {
    field: 'categoryName',
    title: 'pages.workflow.category.name',
    treeNode: true,
  },
  {
    field: 'orderNum',
    title: 'pages.common.order',
  },
  {
    field: 'createTime',
    title: 'pages.common.createTime',
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 'auto',
  },
];
