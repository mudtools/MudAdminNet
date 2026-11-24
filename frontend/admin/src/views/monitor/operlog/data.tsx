import type { OperationLog } from '@/api/monitor/operlog/model';
import type { VxeGridProps } from 'vxe-table';

import { DictEnum } from '@/constants';
import { dateCell } from '@/utils';
import { renderDict } from '@/utils/render';
import { useClipboard } from '@vueuse/core';

const { copy } = useClipboard({ legacy: true });

/** 复制追踪 ID：与 logs/api-*.log 的 TraceId 直接对查 */
async function copyTraceId(traceId: string) {
  await copy(traceId);
  window.message.success('追踪 ID 已复制');
}

/** 「模块 · 动作」：动作缺失时只显示模块，保证列不空 */
export function renderOperation(row: OperationLog) {
  return row.action ? `${row.title} · ${row.action}` : row.title || '-';
}

/** 「对象类型:标识」：批量操作可能只有类型没有单个标识 */
export function renderTarget(row: OperationLog) {
  if (row.targetType) {
    return row.targetId ? `${row.targetType}:${row.targetId}` : row.targetType;
  }
  return row.targetId ?? '-';
}

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 60,
    align: 'center',
  },
  {
    field: 'action',
    title: '操作',
    minWidth: 180,
    showOverflow: 'tooltip',
    formatter({ row }) {
      return renderOperation(row);
    },
  },
  {
    title: '类型',
    field: 'businessType',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.businessType, DictEnum.SYS_OPER_TYPE);
      },
    },
  },
  {
    field: 'targetId',
    title: '操作对象',
    width: 160,
    showOverflow: 'tooltip',
    formatter({ row }) {
      return renderTarget(row);
    },
  },
  { field: 'operName', title: '操作人员', width: 110 },
  { field: 'operIp', title: 'IP地址', width: 130 },
  {
    field: 'operLocation',
    title: 'IP信息',
    width: 180,
    showOverflow: 'tooltip',
  },
  {
    field: 'status',
    title: '操作状态',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_COMMON_STATUS);
      },
    },
  },
  {
    field: 'operTime',
    title: '操作日期',
    width: 170,
    sortable: true,
    formatter: dateCell,
  },
  {
    field: 'costTime',
    title: '操作耗时',
    width: 110,
    sortable: true,
    formatter({ cellValue }) {
      return `${cellValue} ms`;
    },
  },
  {
    field: 'traceId',
    title: '追踪 ID',
    width: 110,
    showOverflow: 'tooltip',
    slots: {
      default: ({ row }) => {
        return row.traceId ? (
          <a class="font-mono text-xs" onClick={() => copyTraceId(row.traceId)}>
            {row.traceId}
          </a>
        ) : (
          '-'
        );
      },
    },
  },
  {
    field: 'operation',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 'auto',
  },
];
