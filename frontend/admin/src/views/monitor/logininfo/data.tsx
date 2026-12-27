import type { VxeGridProps } from 'vxe-table';

import { resolveClientPlatformLabel } from '@/utils/client-platform';
import { renderBrowserIcon, renderDict, renderOsIcon } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';
import { Tooltip } from 'antdv-next';

/** 列表系统列展示：形如 "Windows 10 or Windows Server 2016" 只取首项，详情展示完整值 */
export function resolveOsListLabel(os?: null | string): string {
  if (!os) {
    return '';
  }
  const split = os.split(' or ');
  return split.length === 2 ? (split[0] ?? os) : os;
}

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
    headerAlign: 'center',
  },
  {
    title: 'pages.monitor.logininfo.account',
    field: 'userName',
    minWidth: 110,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
    sortable: true,
  },
  {
    title: 'pages.monitor.logininfo.platform',
    field: 'clientKey',
    minWidth: 140,
    align: 'center',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => {
        return (
          <Tooltip title={row.clientKey}>
            <span>{resolveClientPlatformLabel(row.clientKey)}</span>
          </Tooltip>
        );
      },
    },
  },
  {
    title: 'pages.monitor.logininfo.deviceType',
    field: 'deviceType',
    width: 100,
    align: 'center',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => {
        return row.deviceType
          ? renderDict(row.deviceType, DictEnum.SYS_DEVICE_TYPE)
          : '-';
      },
    },
  },
  {
    title: 'pages.monitor.logininfo.ipaddr',
    field: 'ipaddr',
    minWidth: 130,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
  },
  {
    title: 'pages.monitor.logininfo.ipLocation',
    field: 'loginLocation',
    minWidth: 160,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
  },
  {
    title: 'pages.monitor.logininfo.browser',
    field: 'browser',
    minWidth: 120,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
    slots: {
      default: ({ row }) => {
        return (
          <div class="flex items-center justify-center gap-[6px]">
            {renderBrowserIcon(row.browser, 'shrink-0')}
            {row.browser}
          </div>
        );
      },
    },
  },
  {
    title: 'pages.monitor.logininfo.os',
    field: 'os',
    minWidth: 130,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
    slots: {
      default: ({ row }) => {
        return (
          <div class="flex items-center justify-center gap-[6px]">
            {renderOsIcon(row.os, 'shrink-0')}
            {resolveOsListLabel(row.os)}
          </div>
        );
      },
    },
  },
  {
    title: 'pages.monitor.logininfo.result',
    field: 'status',
    width: 90,
    align: 'center',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_COMMON_STATUS);
      },
    },
  },
  {
    title: 'pages.monitor.logininfo.msg',
    field: 'msg',
    minWidth: 180,
    align: 'center',
    headerAlign: 'center',
    showOverflow: 'tooltip',
  },
  {
    title: 'pages.monitor.logininfo.date',
    field: 'loginTime',
    width: 165,
    align: 'center',
    headerAlign: 'center',
    sortable: true,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 150,
    align: 'center',
    headerAlign: 'center',
  },
];
