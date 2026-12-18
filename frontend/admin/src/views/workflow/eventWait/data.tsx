import type { Recordable } from '@/types';
import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

/** 「操作」依赖页面内的权限指令与确认逻辑，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  {
    field: 'eventType',
    minWidth: 120,
    slots: {
      default: ({ row }) =>
        renderDict(row.eventType ?? '', DictEnum.WF_EVENT_TYPE, {
          fallback: row.eventTypeName ?? row.eventType ?? '',
        }),
    },
    title: 'pages.workflow.eventWait.eventType',
  },
  {
    field: 'eventName',
    minWidth: 140,
    title: 'pages.workflow.eventWait.eventName',
  },
  {
    field: 'status',
    minWidth: 100,
    slots: {
      default: ({ row }: Recordable<any>) =>
        renderDict(row.status ?? '', DictEnum.WF_EVENT_WAIT_STATUS),
    },
    title: 'pages.common.status',
  },
  {
    field: 'nextTriggerAt',
    minWidth: 170,
    title: 'pages.workflow.eventWait.nextTrigger',
    formatter: dateCell,
  },
  {
    field: 'retryCount',
    minWidth: 120,
    slots: {
      default: ({ row }) => `${row.retryCount ?? 0}/${row.maxRetryCount ?? 0}`,
    },
    title: 'pages.workflow.eventWait.retry',
  },
  {
    field: 'nodeCode',
    minWidth: 120,
    title: 'pages.workflow.eventWait.nodeCode',
  },
  { field: 'flowName', minWidth: 140, title: 'pages.workflow.eventWait.flow' },
  {
    field: 'lastError',
    minWidth: 220,
    showOverflow: 'tooltip',
    title: 'pages.workflow.eventWait.lastError',
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 170,
  },
];
