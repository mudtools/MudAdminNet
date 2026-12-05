import type { FlowDelegate } from '@/api/workflow/delegate/model';
import type { VxeGridProps } from 'vxe-table';

import { OptionsTag } from '@/components/table';
import { $t } from '@/locales';
import { dateCell, formatDateTime, parseDate } from '@mud/foundation';

/** 委托范围类型（与后端 WorkflowDelegateScope 对齐） */
export const scopeOptions = [
  { label: 'pages.workflow.delegate.scopeOptions.all', value: 'ALL' },
  { label: 'pages.workflow.delegate.scopeOptions.category', value: 'CATEGORY' },
  {
    label: 'pages.workflow.delegate.scopeOptions.definition',
    value: 'DEFINITION',
  },
];

export const enabledOptions = [
  { label: 'pages.common.enable', value: 1 },
  { label: 'pages.common.disable', value: 0 },
];

/** 生效状态（由启用位、时间窗与后端 active 共同判定） */
const statusOptions = [
  {
    label: 'pages.workflow.delegate.statusOptions.active',
    value: 'ACTIVE',
    color: 'green',
  },
  {
    label: 'pages.workflow.delegate.statusOptions.pending',
    value: 'PENDING',
    color: 'orange',
  },
  {
    label: 'pages.workflow.delegate.statusOptions.expired',
    value: 'EXPIRED',
    color: 'default',
  },
  {
    label: 'pages.workflow.delegate.statusOptions.disabled',
    value: 'DISABLED',
    color: 'red',
  },
];

function delegateStatus(row: FlowDelegate) {
  if (row.enabled === 0) {
    return 'DISABLED';
  }
  if (row.active) {
    return 'ACTIVE';
  }
  const end = parseDate(row.endAt);
  return end && end.valueOf() <= Date.now() ? 'EXPIRED' : 'PENDING';
}

function scaleLabel(row: FlowDelegate) {
  if (row.scopeType === 'CATEGORY') {
    return $t('pages.workflow.delegate.scopeCategory', {
      name: row.scopeName ?? row.scopeId ?? '',
    });
  }
  if (row.scopeType === 'DEFINITION') {
    return $t('pages.workflow.delegate.scopeDefinition', {
      name: row.scopeName ?? row.scopeId ?? '',
    });
  }
  return $t('pages.workflow.delegate.scopeOptions.all');
}

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    title: 'pages.workflow.delegate.delegator',
    field: 'delegatorName',
    align: 'left',
    headerAlign: 'center',
    minWidth: 130,
    slots: {
      default: ({ row }: { row: FlowDelegate }) =>
        row.delegatorName ?? row.delegatorId,
    },
  },
  {
    title: 'pages.workflow.delegate.delegate',
    field: 'delegateName',
    align: 'left',
    headerAlign: 'center',
    minWidth: 130,
    slots: {
      default: ({ row }: { row: FlowDelegate }) =>
        row.delegateName ?? row.delegateId,
    },
  },
  {
    title: 'pages.workflow.delegate.scope',
    field: 'scopeType',
    align: 'left',
    headerAlign: 'center',
    minWidth: 180,
    slots: {
      default: ({ row }: { row: FlowDelegate }) => scaleLabel(row),
    },
  },
  {
    title: 'pages.workflow.delegate.effectiveTime',
    field: 'startAt',
    align: 'center',
    headerAlign: 'center',
    minWidth: 320,
    slots: {
      default: ({ row }: { row: FlowDelegate }) =>
        `${formatDateTime(row.startAt)} ~ ${formatDateTime(row.endAt)}`,
    },
  },
  {
    title: 'pages.common.status',
    field: 'active',
    width: 100,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }: { row: FlowDelegate }) => (
        <OptionsTag
          options={statusOptions.map((item) => ({
            ...item,
            label: $t(item.label),
          }))}
          value={delegateStatus(row)}
        />
      ),
    },
  },
  {
    title: 'pages.workflow.delegate.remark',
    field: 'remark',
    align: 'left',
    headerAlign: 'center',
    minWidth: 160,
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
