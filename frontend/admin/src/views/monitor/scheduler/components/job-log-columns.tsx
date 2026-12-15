import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    field: 'jobName',
    title: 'pages.monitor.scheduler.log.jobName',
    minWidth: 140,
    formatter: ({ row }) => row.jobDisplayName ?? row.jobName,
  },
  {
    field: 'jobGroup',
    title: 'pages.monitor.scheduler.log.jobGroup',
    width: 100,
  },
  {
    field: 'executorName',
    title: 'pages.monitor.scheduler.job.executor',
    minWidth: 140,
  },
  {
    field: 'logType',
    title: 'pages.monitor.scheduler.log.logType',
    width: 110,
    formatter: ({ cellValue }) =>
      $t(
        cellValue === 'misfire'
          ? 'pages.monitor.scheduler.enum.logTypeMisfire'
          : 'pages.monitor.scheduler.enum.logTypeExecution',
      ),
  },
  {
    field: 'status',
    title: 'pages.monitor.scheduler.log.executionStatus',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_COMMON_STATUS);
      },
    },
  },
  {
    field: 'misfireReasonCode',
    title: 'pages.monitor.scheduler.log.misfireReasonCode',
    width: 150,
    formatter: ({ row }) => {
      if (row.logType !== 'misfire') {
        return '-';
      }
      const key =
        {
          job_in_execution: 'misfireReasonJobInExecution',
          scheduler_not_running: 'misfireReasonSchedulerNotRunning',
          unknown: 'misfireReasonUnknown',
        }[row.misfireReasonCode as string] ?? 'misfireReasonUnknown';
      return $t(`pages.monitor.scheduler.log.${key}`);
    },
  },
  {
    field: 'jobMessage',
    title: 'pages.monitor.scheduler.log.jobMessage',
    minWidth: 180,
  },
  {
    field: 'startTime',
    title: 'pages.monitor.scheduler.log.startTime',
    sortable: true,
    width: 170,
    formatter: dateCell,
  },
  {
    field: 'costTime',
    title: 'pages.monitor.scheduler.log.costTime',
    sortable: true,
    width: 110,
    formatter({ cellValue }) {
      return `${cellValue} ms`;
    },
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
