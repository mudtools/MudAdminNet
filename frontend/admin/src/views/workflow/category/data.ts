import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: '序号',
    width: 70,
    align: 'left',
  },
  {
    field: 'categoryName',
    title: '分类名称',
    treeNode: true,
  },
  {
    field: 'orderNum',
    title: '排序',
  },
  {
    field: 'createTime',
    title: '创建时间',
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 'auto',
  },
];
