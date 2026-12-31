import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

/** 自动任务列：名称与最近结果需多行展示，关闭溢出裁剪 */
export const autoTaskColumns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    field: 'jobName',
    title: 'pages.ai.agentRun.autoTask.columnName',
    minWidth: 180,
    showOverflow: false,
    slots: { default: 'name' },
  },
  {
    field: 'agentName',
    title: 'pages.ai.agentRun.autoTask.columnAgent',
    width: 170,
    slots: { default: 'agent' },
  },
  {
    field: 'schedule',
    title: 'pages.ai.agentRun.autoTask.columnSchedule',
    width: 170,
    slots: { default: 'schedule' },
  },
  {
    field: 'status',
    title: 'pages.ai.agentRun.autoTask.columnStatus',
    width: 130,
    slots: { default: 'status' },
  },
  {
    field: 'nextFireTime',
    title: 'pages.ai.agentRun.autoTask.columnNextFireTime',
    width: 170,
    slots: { default: 'nextFireTime' },
  },
  {
    field: 'lastRun',
    title: 'pages.ai.agentRun.autoTask.columnLastRun',
    width: 230,
    showOverflow: false,
    slots: { default: 'lastRun' },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 320,
  },
];

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    title: 'pages.ai.agentRun.columnRunKey',
    field: 'runKey',
    minWidth: 230,
    showOverflow: 'tooltip',
  },
  {
    title: 'pages.ai.agentRun.columnJob',
    field: 'jobName',
    minWidth: 140,
    showOverflow: 'tooltip',
  },
  {
    title: 'pages.ai.agentRun.columnStatus',
    field: 'status',
    width: 130,
    slots: { default: 'status' },
  },
  {
    title: 'pages.ai.agentRun.columnIdentity',
    field: 'runIdentity',
    width: 120,
    slots: { default: 'identity' },
  },
  {
    title: 'pages.ai.agentRun.columnTurns',
    field: 'usedTurns',
    width: 100,
    slots: { default: 'turns' },
  },
  {
    title: 'pages.ai.agentRun.columnTokens',
    field: 'usedTokens',
    width: 140,
    slots: { default: 'tokens' },
  },
  {
    title: 'pages.ai.agentRun.columnDelivery',
    field: 'deliveryStatus',
    width: 100,
    slots: { default: 'delivery' },
  },
  {
    title: 'pages.ai.agentRun.columnStartedAt',
    field: 'startedAt',
    width: 170,
    formatter: dateCell,
  },
  {
    title: 'pages.ai.agentRun.columnCreateTime',
    field: 'createTime',
    width: 170,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 340,
  },
];
