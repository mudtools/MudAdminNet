import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';
import { Tag } from 'antdv-next';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  { type: 'seq', title: '序号', width: 50, align: 'center' },
  { title: '提示词标识', field: 'promptKey', width: 200, showOverflow: true },
  { title: '名称', field: 'name', width: 180, showOverflow: true },
  {
    title: '正文',
    field: 'content',
    minWidth: 260,
    showOverflow: true,
  },
  {
    title: '版本',
    field: 'version',
    width: 90,
    align: 'center',
    slots: {
      default: ({ row }) => <Tag color="blue">v{row.version ?? 1}</Tag>,
    },
  },
  { title: '备注', field: 'remark', width: 180, showOverflow: true },
  {
    title: '更新时间',
    field: 'updateTime',
    width: 180,
    formatter: dateCell,
  },
  {
    title: '操作',
    field: 'action',
    fixed: 'right',
    width: 150,
    resizable: false,
    slots: { default: 'action' },
  },
];
