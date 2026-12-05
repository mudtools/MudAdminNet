import type { Recordable } from '@/types';
import type { VxeGridProps } from 'vxe-table';

import { h } from 'vue';

import { $t } from '@/locales';
import { dateCell } from '@mud/foundation';
import { Tag } from 'antdv-next';

/** 状态 → 展示名与色板（与后端 WorkflowEventNames.StatusName 口径一致） */
export const STATUS_META: Record<string, { color: string; text: string }> = {
  WAITING: {
    color: 'processing',
    text: 'pages.workflow.eventWait.status.waiting',
  },
  RUNNING: { color: 'blue', text: 'pages.workflow.eventWait.status.running' },
  RETRY: { color: 'warning', text: 'pages.workflow.eventWait.status.retry' },
  DEAD: { color: 'error', text: 'pages.workflow.eventWait.status.dead' },
  CANCELLED: {
    color: 'default',
    text: 'pages.workflow.eventWait.status.cancelled',
  },
};

/** 「操作」依赖页面内的权限指令与确认逻辑，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  {
    field: 'eventTypeName',
    minWidth: 120,
    slots: {
      default: ({ row }) => row.eventTypeName ?? row.eventType,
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
      default: ({ row }: Recordable<any>) => {
        const meta = STATUS_META[row.status as string];
        return meta
          ? h(Tag, { color: meta.color }, () => $t(meta.text))
          : (row.status as string);
      },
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
