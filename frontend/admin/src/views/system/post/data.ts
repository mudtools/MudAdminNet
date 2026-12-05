import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.post.code',
    field: 'postCode',
  },
  {
    title: 'pages.system.post.category',
    field: 'postCategory',
  },
  {
    title: 'pages.system.post.name',
    field: 'postName',
  },
  {
    title: 'pages.common.order',
    field: 'postSort',
  },
  {
    title: 'pages.common.status',
    field: 'status',
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_NORMAL_DISABLE);
      },
    },
  },
  {
    title: 'pages.common.createTime',
    field: 'createTime',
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
