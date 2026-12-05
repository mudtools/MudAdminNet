import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 50, align: 'center' },
  {
    title: 'pages.system.moduleSeed.moduleName',
    field: 'moduleName',
    minWidth: 140,
  },
  {
    title: 'pages.system.moduleSeed.seedVersion',
    field: 'seedVersion',
    width: 120,
  },
  {
    title: 'pages.system.moduleSeed.menuCount',
    field: 'menuCount',
    width: 90,
  },
  {
    title: 'pages.system.moduleSeed.dictTypeCount',
    field: 'dictTypeCount',
    width: 110,
  },
  {
    title: 'pages.system.moduleSeed.dictDataCount',
    field: 'dictDataCount',
    width: 110,
  },
  {
    title: 'pages.system.moduleSeed.configCount',
    field: 'configCount',
    width: 90,
  },
  {
    title: 'pages.system.moduleSeed.appliedAt',
    field: 'appliedAt',
    formatter: dateCell,
    minWidth: 180,
  },
];
