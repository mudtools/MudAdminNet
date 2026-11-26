import type { FlowDelegate } from '@/api/workflow/delegate/model';
import type { VxeGridProps } from 'vxe-table';

import { OptionsTag } from '@/components/table';
import { dateCell, formatDateTime, parseDate } from '@mud/foundation';

/** 委托范围类型（与后端 WorkflowDelegateScope 对齐） */
export const scopeOptions = [
  { label: '全部流程', value: 'ALL' },
  { label: '指定分类', value: 'CATEGORY' },
  { label: '指定流程', value: 'DEFINITION' },
];

export const enabledOptions = [
  { label: '启用', value: 1 },
  { label: '停用', value: 0 },
];

/** 生效状态（由启用位、时间窗与后端 active 共同判定） */
const statusOptions = [
  { label: '生效中', value: 'ACTIVE', color: 'green' },
  { label: '未生效', value: 'PENDING', color: 'orange' },
  { label: '已过期', value: 'EXPIRED', color: 'default' },
  { label: '已停用', value: 'DISABLED', color: 'red' },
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
    return `分类：${row.scopeName ?? row.scopeId ?? ''}`;
  }
  if (row.scopeType === 'DEFINITION') {
    return `流程：${row.scopeName ?? row.scopeId ?? ''}`;
  }
  return '全部流程';
}

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    title: '委托人',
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
    title: '代理人',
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
    title: '委托范围',
    field: 'scopeType',
    align: 'left',
    headerAlign: 'center',
    minWidth: 180,
    slots: {
      default: ({ row }: { row: FlowDelegate }) => scaleLabel(row),
    },
  },
  {
    title: '生效时间',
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
    title: '状态',
    field: 'active',
    width: 100,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }: { row: FlowDelegate }) => (
        <OptionsTag options={statusOptions} value={delegateStatus(row)} />
      ),
    },
  },
  {
    title: '备注',
    field: 'remark',
    align: 'left',
    headerAlign: 'center',
    minWidth: 160,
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
