import type { FlowTrigger } from '@/api/workflow/trigger/model';
import type { VxeGridProps } from 'vxe-table';

import { DictEnum } from '@/constants';
import { dateCell } from '@/utils';
import { renderDict } from '@/utils/render';

/** 来源类型选项（与后端 WorkflowTriggerSourceType 对齐） */
export const sourceTypeOptions = [
  { label: 'Webhook', value: 'WEBHOOK' },
  { label: '定时器', value: 'TIMER' },
  { label: '领域事件', value: 'EVENT' },
];

/** 版本策略选项（与后端 WorkflowTriggerVersionPolicy 对齐） */
export const versionPolicyOptions = [
  { label: '跟随最新发布版本', value: 'latest' },
  { label: '固定版本', value: 'fixed' },
];

/** 启用状态选项 */
export const enabledOptions = [
  { label: '启用', value: 1 },
  { label: '停用', value: 0 },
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
    return row.hasWebhookSecret ? '已配置签名密钥' : '未配置签名密钥';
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
    title: '编码',
    field: 'code',
    align: 'left',
    headerAlign: 'center',
    minWidth: 150,
  },
  {
    title: '名称',
    field: 'name',
    align: 'left',
    headerAlign: 'center',
    minWidth: 160,
  },
  {
    title: '来源',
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
    title: '绑定流程',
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
    title: '触发条件',
    field: 'condition',
    align: 'left',
    headerAlign: 'center',
    minWidth: 200,
    slots: {
      default: ({ row }) => triggerConditionText(row),
    },
  },
  {
    title: '下次触发',
    field: 'nextFireAt',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    title: '状态',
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
    title: '创建时间',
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
    title: '操作',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
