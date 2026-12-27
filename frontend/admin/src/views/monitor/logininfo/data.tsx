import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { renderBrowserIcon, renderDict, renderOsIcon } from '@/utils/render';
import { CLIENT_IDS, dateCell, DictEnum } from '@mud/foundation';
import { Tooltip } from 'antdv-next';

/** 内置三端客户端标识 → 平台名称 i18n 键（唯一映射，列表/筛选/详情共用） */
export const LOGIN_PLATFORM_LABEL_KEYS: Record<string, string> = {
  [CLIENT_IDS.admin]: 'pages.monitor.logininfo.platformAdmin',
  [CLIENT_IDS.biz]: 'pages.monitor.logininfo.platformBiz',
  [CLIENT_IDS.app]: 'pages.monitor.logininfo.platformApp',
};

/** 平台筛选选项（label 使用 i18n 键，由 SearchForm 统一翻译） */
export const LOGIN_PLATFORM_OPTIONS = [
  { label: 'pages.monitor.logininfo.platformAdmin', value: CLIENT_IDS.admin },
  { label: 'pages.monitor.logininfo.platformBiz', value: CLIENT_IDS.biz },
  { label: 'pages.monitor.logininfo.platformApp', value: CLIENT_IDS.app },
];

/**
 * 解析登录平台可读名称：内置三端映射为 i18n 名称，未知客户端回退原始标识。
 */
export function resolveLoginPlatformLabel(
  clientKey: null | string | undefined,
  t: (key: string) => string = $t,
): string {
  if (!clientKey) {
    return '-';
  }
  const key = LOGIN_PLATFORM_LABEL_KEYS[clientKey];
  return key ? t(key) : clientKey;
}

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
            <span>{resolveLoginPlatformLabel(row.clientKey)}</span>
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
