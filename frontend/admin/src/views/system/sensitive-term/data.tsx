import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: '序号',
    width: 50,
    align: 'center',
  },
  {
    title: '真实敏感词',
    field: 'term',
    minWidth: 130,
    showOverflow: true,
  },
  {
    title: '展示别名',
    field: 'alias',
    minWidth: 130,
    showOverflow: true,
  },
  {
    title: '状态',
    field: 'enabled',
    width: 100,
    slots: { default: 'enabled' },
  },
  {
    title: '生效时间窗',
    field: 'effectiveFrom',
    minWidth: 230,
    slots: { default: 'effective' },
  },
  {
    title: '豁免角色',
    field: 'exemptRoleKeys',
    minWidth: 140,
    slots: { default: 'exemptRoleKeys' },
  },
  {
    title: '豁免权限',
    field: 'exemptPerms',
    minWidth: 160,
    slots: { default: 'exemptPerms' },
  },
  {
    title: '备注',
    field: 'remark',
    minWidth: 160,
    showOverflow: true,
  },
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
    slots: { default: 'action' },
    resizable: false,
    width: 'auto',
  },
];
