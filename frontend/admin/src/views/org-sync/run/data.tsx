import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.orgSync.sourceId',
    field: 'sourceId',
    width: 140,
    align: 'center',
  },
  {
    title: 'pages.system.orgSync.triggerType',
    field: 'triggerType',
    width: 120,
    align: 'center',
  },
  {
    title: 'pages.system.orgSync.dryRunFlag',
    field: 'dryRun',
    width: 90,
    align: 'center',
    slots: {
      default: ({ row }) => (
        <a-tag color={row.dryRun ? 'orange' : 'green'}>
          {row.dryRun
            ? $t('pages.system.orgSync.yes')
            : $t('pages.system.orgSync.no')}
        </a-tag>
      ),
    },
  },
  {
    title: 'pages.system.orgSync.status',
    field: 'status',
    width: 110,
    align: 'center',
  },
  {
    field: 'startedAt',
    title: 'pages.system.orgSync.startedAt',
    width: 160,
    align: 'center',
    formatter: dateCell,
  },
  {
    field: 'finishedAt',
    title: 'pages.system.orgSync.finishedAt',
    width: 160,
    align: 'center',
    formatter: dateCell,
  },
  {
    field: 'errorMessage',
    title: 'pages.system.orgSync.errorMessage',
    minWidth: 200,
    align: 'left',
    headerAlign: 'center',
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 80,
  },
];
