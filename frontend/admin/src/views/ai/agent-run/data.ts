import type { AiAgentRunStatus } from '@mud/contracts/ai';
import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

/** 状态筛选与列表配色共用的展示名（i18n key 前缀 pages.ai.agentRun.status） */
export const RUN_STATUS_TEXT_KEYS: Record<string, string> = {
  Cancelled: 'pages.ai.agentRun.status.Cancelled',
  Failed: 'pages.ai.agentRun.status.Failed',
  Interrupted: 'pages.ai.agentRun.status.Interrupted',
  NeedsAttention: 'pages.ai.agentRun.status.NeedsAttention',
  Pending: 'pages.ai.agentRun.status.Pending',
  Running: 'pages.ai.agentRun.status.Running',
  Succeeded: 'pages.ai.agentRun.status.Succeeded',
};

/** 状态标签配色：成功绿 / 失败红 / 需人工橙 / 运行中蓝 / 其余中性 */
const STATUS_TAG_COLORS: Record<AiAgentRunStatus, string> = {
  Cancelled: 'default',
  Failed: 'red',
  Interrupted: 'default',
  NeedsAttention: 'orange',
  Pending: 'default',
  Running: 'blue',
  Succeeded: 'green',
};

/** 运行身份展示名（i18n key 前缀 pages.ai.agentRun.identity） */
export const RUN_IDENTITY_TEXT_KEYS: Record<string, string> = {
  creator: 'pages.ai.agentRun.identity.creator',
  system: 'pages.ai.agentRun.identity.system',
};

/** 投递状态展示名（i18n key 前缀 pages.ai.agentRun.delivery） */
export const DELIVERY_TEXT_KEYS: Record<string, string> = {
  Delivered: 'pages.ai.agentRun.delivery.Delivered',
  Failed: 'pages.ai.agentRun.delivery.Failed',
  Pending: 'pages.ai.agentRun.delivery.Pending',
  Skipped: 'pages.ai.agentRun.delivery.Skipped',
};

export function runStatusColor(status: string): string {
  return STATUS_TAG_COLORS[status as AiAgentRunStatus] ?? 'default';
}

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
