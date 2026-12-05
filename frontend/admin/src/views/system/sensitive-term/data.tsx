import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.sensitiveTerm.term',
    field: 'term',
    minWidth: 130,
    showOverflow: true,
  },
  {
    title: 'pages.system.sensitiveTerm.alias',
    field: 'alias',
    minWidth: 130,
    showOverflow: true,
  },
  {
    title: 'pages.common.status',
    field: 'enabled',
    width: 100,
    slots: { default: 'enabled' },
  },
  {
    title: 'pages.system.sensitiveTerm.effectiveWindow',
    field: 'effectiveFrom',
    minWidth: 230,
    slots: { default: 'effective' },
  },
  {
    title: 'pages.system.sensitiveTerm.exemptRoleKeys',
    field: 'exemptRoleKeys',
    minWidth: 140,
    slots: { default: 'exemptRoleKeys' },
  },
  {
    title: 'pages.system.sensitiveTerm.exemptPerms',
    field: 'exemptPerms',
    minWidth: 160,
    slots: { default: 'exemptPerms' },
  },
  {
    title: 'pages.system.sensitiveTerm.remark',
    field: 'remark',
    minWidth: 160,
    showOverflow: true,
  },
  {
    title: 'pages.system.sensitiveTerm.updateTime',
    field: 'updateTime',
    width: 180,
    formatter: dateCell,
  },
  {
    title: 'pages.common.action',
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    resizable: false,
    width: 'auto',
  },
];
