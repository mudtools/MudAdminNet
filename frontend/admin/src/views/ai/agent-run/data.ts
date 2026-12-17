import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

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
