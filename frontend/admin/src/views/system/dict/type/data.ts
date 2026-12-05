import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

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
  },
  {
    title: 'pages.system.dict.type.type',
    field: 'dictType',
  },
  {
    title: 'pages.system.dict.type.remark',
    field: 'remark',
  },
  {
    title: 'pages.common.createTime',
    field: 'createTime',
    formatter: dateCell,
    width: 150,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: '110',
  },
];
