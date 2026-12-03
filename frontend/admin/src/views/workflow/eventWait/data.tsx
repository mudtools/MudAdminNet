import type { Recordable } from '@/types';
import type { VxeGridProps } from 'vxe-table';

import { h } from 'vue';

import { dateCell } from '@mud/foundation';
import { Tag } from 'antdv-next';

/** 状态 → 展示名与色板（与后端 WorkflowEventNames.StatusName 口径一致） */
export const STATUS_META: Record<string, { color: string; text: string }> = {
  WAITING: { color: 'processing', text: '待触发' },
  RUNNING: { color: 'blue', text: '执行中' },
  RETRY: { color: 'warning', text: '重试中' },
  DEAD: { color: 'error', text: '已死' },
  CANCELLED: { color: 'default', text: '已取消' },
};

/** 「操作」依赖页面内的权限指令与确认逻辑，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  {
    field: 'eventTypeName',
    minWidth: 120,
    slots: {
      default: ({ row }) => row.eventTypeName ?? row.eventType,
    },
    title: '事件类型',
  },
  { field: 'eventName', minWidth: 140, title: '事件名称' },
  {
    field: 'status',
    minWidth: 100,
    slots: {
      default: ({ row }: Recordable<any>) => {
        const meta = STATUS_META[row.status as string];
        return meta
          ? h(Tag, { color: meta.color }, () => meta.text)
          : (row.status as string);
      },
    },
    title: '状态',
  },
  {
    field: 'nextTriggerAt',
    minWidth: 170,
    title: '下次触发',
    formatter: dateCell,
  },
  {
    field: 'retryCount',
    minWidth: 120,
    slots: {
      default: ({ row }) => `${row.retryCount ?? 0}/${row.maxRetryCount ?? 0}`,
    },
    title: '重试',
  },
  { field: 'nodeCode', minWidth: 120, title: '事件节点' },
  { field: 'flowName', minWidth: 140, title: '流程' },
  {
    field: 'lastError',
    minWidth: 220,
    showOverflow: 'tooltip',
    title: '最后错误',
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    width: 170,
  },
];
