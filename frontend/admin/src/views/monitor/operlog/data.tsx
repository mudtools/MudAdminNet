import type { OperationLog } from '@/api/monitor/operlog/model';
import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';
import { useClipboard } from '@vueuse/core';

const { copy } = useClipboard({ legacy: true });

/** 复制追踪 ID：与 logs/api-*.log 的 TraceId 直接对查 */
async function copyTraceId(traceId: string) {
  await copy(traceId);
  window.message.success($t('pages.monitor.operlog.traceCopied'));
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
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    field: 'action',
    title: 'pages.common.action',
    minWidth: 180,
    showOverflow: 'tooltip',
    formatter({ row }) {
      return renderOperation(row);
    },
  },
  {
    title: 'pages.monitor.operlog.type',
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
    title: 'pages.monitor.operlog.target',
    width: 160,
    showOverflow: 'tooltip',
    formatter({ row }) {
      return renderTarget(row);
    },
  },
  { field: 'operName', title: 'pages.monitor.operlog.operator', width: 110 },
  { field: 'operIp', title: 'pages.monitor.operlog.ipAddress', width: 130 },
  {
    field: 'operLocation',
    title: 'pages.monitor.operlog.ipLocation',
    width: 180,
    showOverflow: 'tooltip',
  },
  {
    field: 'status',
    title: 'pages.monitor.operlog.status',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_COMMON_STATUS);
      },
    },
  },
  {
    field: 'operTime',
    title: 'pages.monitor.operlog.operDate',
    width: 170,
    sortable: true,
    formatter: dateCell,
  },
  {
    field: 'costTime',
    title: 'pages.monitor.operlog.cost',
    width: 110,
    sortable: true,
    formatter({ cellValue }) {
      return `${cellValue} ms`;
    },
  },
  {
    field: 'traceId',
    title: 'pages.monitor.operlog.traceId',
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
    title: 'pages.common.action',
    resizable: false,
    width: 'auto',
  },
];
