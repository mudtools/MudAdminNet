import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';
import { Tag } from 'antdv-next';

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
    width: 200,
    showOverflow: true,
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
    minWidth: 260,
    showOverflow: true,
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
    width: 150,
    resizable: false,
    slots: { default: 'action' },
  },
];
