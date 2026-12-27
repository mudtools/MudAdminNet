import type { OperationLog } from '@/api/monitor/operlog/model';
import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { resolveClientPlatformLabel } from '@/utils/client-platform';
import { renderDict } from '@/utils/render';
import { CopyOutlined } from '@antdv-next/icons';
import { dateCell, DictEnum } from '@mud/foundation';
import { useClipboard } from '@vueuse/core';
import { Tooltip } from 'antdv-next';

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

/** 来源终端：平台友好名 + 设备类型标签，未知客户端回退原始标识 */
export function renderSourceTerminal(row: OperationLog) {
  const raw = [row.clientKey, row.deviceType].filter(Boolean).join(' / ');
  const label = resolveClientPlatformLabel(row.clientKey);
  const device = row.deviceType
    ? renderDict(row.deviceType, DictEnum.SYS_DEVICE_TYPE)
    : null;
  return {
    content: (
      <div class="flex items-center justify-center gap-1">
        <span>{label}</span>
        {device}
      </div>
    ),
    tooltip: raw || '-',
  };
}

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 55, align: 'center', headerAlign: 'center' },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 55,
    align: 'center',
    headerAlign: 'center',
  },
  {
    field: 'action',
    title: 'pages.monitor.operlog.action',
    minWidth: 200,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
    formatter({ row }) {
      return renderOperation(row);
    },
  },
  {
    field: 'businessType',
    title: 'pages.monitor.operlog.businessType',
    width: 95,
    align: 'center',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => {
        return renderDict(row.businessType, DictEnum.SYS_OPER_TYPE);
      },
    },
  },
  {
    field: 'targetId',
    title: 'pages.monitor.operlog.target',
    minWidth: 140,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
    formatter({ row }) {
      return renderTarget(row);
    },
  },
  {
    field: 'operName',
    title: 'pages.monitor.operlog.operator',
    width: 100,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
  },
  {
    field: 'clientKey',
    title: 'pages.monitor.operlog.sourceTerminal',
    width: 140,
    align: 'center',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => {
        const { content, tooltip } = renderSourceTerminal(row);
        return <Tooltip title={tooltip}>{content}</Tooltip>;
      },
    },
  },
  {
    field: 'operIp',
    title: 'pages.monitor.operlog.ipAddress',
    minWidth: 170,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
    slots: {
      default: ({ row }) => {
        return (
          <div class="flex flex-col items-center leading-tight">
            <span>{row.operIp || '-'}</span>
            <span class="text-xs opacity-60">{row.operLocation || '-'}</span>
          </div>
        );
      },
    },
  },
  {
    field: 'status',
    title: 'pages.monitor.operlog.status',
    width: 90,
    align: 'center',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => {
        const tag = renderDict(row.status, DictEnum.SYS_COMMON_STATUS);
        if (Number(row.status) !== 1) {
          return tag;
        }
        const reason =
          row.errorMsg || $t('pages.monitor.operlog.failReasonFallback');
        return (
          <Tooltip title={reason}>
            <span>{tag}</span>
          </Tooltip>
        );
      },
    },
  },
  {
    field: 'operTime',
    title: 'pages.monitor.operlog.operTime',
    width: 165,
    align: 'center',
    headerAlign: 'center',
    sortable: true,
    formatter: dateCell,
  },
  {
    field: 'costTime',
    title: 'pages.monitor.operlog.cost',
    width: 95,
    align: 'center',
    headerAlign: 'center',
    sortable: true,
    formatter({ cellValue }) {
      return cellValue == null ? '-' : `${cellValue} ms`;
    },
  },
  {
    field: 'traceId',
    title: 'pages.monitor.operlog.traceId',
    width: 130,
    align: 'center',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => {
        const traceId = row.traceId as string | undefined;
        if (!traceId) {
          return '-';
        }
        return (
          <Tooltip title={traceId}>
            <span class="inline-flex items-center justify-center gap-1">
              <span class="font-mono text-xs">{`${traceId.slice(0, 8)}…`}</span>
              <a
                onClick={(event: MouseEvent) => {
                  event.stopPropagation();
                  void copyTraceId(traceId);
                }}
              >
                <CopyOutlined />
              </a>
            </span>
          </Tooltip>
        );
      },
    },
  },
  {
    field: 'operation',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 80,
    align: 'center',
    headerAlign: 'center',
    resizable: false,
  },
];
