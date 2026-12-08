import type { FlowTrigger } from '@/api/workflow/trigger/model';
import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

/** 来源类型选项（与后端 WorkflowTriggerSourceType 对齐） */
export const sourceTypeOptions = [
  { label: 'Webhook', value: 'WEBHOOK' },
  { label: 'pages.workflow.trigger.sourceTypeOptions.timer', value: 'TIMER' },
  { label: 'pages.workflow.trigger.sourceTypeOptions.event', value: 'EVENT' },
];

/** 版本策略选项（与后端 WorkflowTriggerVersionPolicy 对齐） */
export const versionPolicyOptions = [
  {
    label: 'pages.workflow.trigger.versionPolicyOptions.latest',
    value: 'latest',
  },
  {
    label: 'pages.workflow.trigger.versionPolicyOptions.fixed',
    value: 'fixed',
  },
];

/** 启用状态选项 */
export const enabledOptions = [
  { label: 'pages.common.enable', value: 1 },
  { label: 'pages.common.disable', value: 0 },
];

/** 触发条件摘要：EVENT 显示事件名，TIMER 显示 cron，WEBHOOK 显示签名状态 */
export function triggerConditionText(row: FlowTrigger) {
  if (row.sourceType === 'EVENT') {
    return row.eventKey || '-';
  }
  if (row.sourceType === 'TIMER') {
    return row.timerCron
      ? `${row.timerCron}${row.timerTimezone ? ` (${row.timerTimezone})` : ''}`
      : '-';
  }
  if (row.sourceType === 'WEBHOOK') {
    return row.hasWebhookSecret
      ? $t('pages.workflow.trigger.webhookSecretConfigured')
      : $t('pages.workflow.trigger.webhookSecretMissing');
  }
  return '-';
}

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    title: 'pages.workflow.trigger.code',
    field: 'code',
    align: 'left',
    headerAlign: 'center',
    minWidth: 150,
  },
  {
    title: 'pages.workflow.trigger.name',
    field: 'name',
    align: 'left',
    headerAlign: 'center',
    minWidth: 160,
  },
  {
    title: 'pages.workflow.trigger.source',
    field: 'sourceType',
    align: 'center',
    headerAlign: 'center',
    width: 110,
    slots: {
      default: ({ row }) =>
        renderDict(row.sourceType, DictEnum.WF_TRIGGER_SOURCE),
    },
  },
  {
    title: 'pages.workflow.trigger.boundFlow',
    field: 'flowName',
    align: 'left',
    headerAlign: 'center',
    minWidth: 200,
    slots: {
      default: ({ row }) =>
        row.flowName
          ? `${row.flowName}${row.flowCode ? ` (${row.flowCode})` : ''}`
          : '-',
    },
  },
  {
    title: 'pages.workflow.trigger.condition',
    field: 'condition',
    align: 'left',
    headerAlign: 'center',
    minWidth: 200,
    slots: {
      default: ({ row }) => triggerConditionText(row),
    },
  },
  {
    title: 'pages.workflow.trigger.nextFire',
    field: 'nextFireAt',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    title: 'pages.common.status',
    field: 'enabled',
    width: 90,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) =>
        renderDict(String(row.enabled), DictEnum.SYS_NORMAL_DISABLE),
    },
  },
  {
    title: 'pages.common.createTime',
    field: 'createTime',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
