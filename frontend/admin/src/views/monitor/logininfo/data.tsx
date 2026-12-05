import type { VxeGridProps } from 'vxe-table';

import { renderBrowserIcon, renderDict, renderOsIcon } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    title: 'pages.monitor.logininfo.account',
    field: 'userName',
  },
  {
    title: 'pages.monitor.logininfo.platform',
    field: 'clientKey',
  },
  {
    title: 'pages.monitor.logininfo.ipaddr',
    field: 'ipaddr',
  },
  {
    title: 'pages.monitor.logininfo.ipLocation',
    field: 'loginLocation',
    width: 200,
  },
  {
    title: 'pages.monitor.logininfo.browser',
    field: 'browser',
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
    slots: {
      default: ({ row }) => {
        /**
         *  Windows 10 or Windows Server 2016 太长了 分割一下 详情依旧能看到详细的
         */
        let value = row.os;
        if (value) {
          const split = value.split(' or ');
          if (split.length === 2) {
            value = split[0];
          }
        }
        return (
          <div class="flex items-center justify-center gap-[6px]">
            {renderOsIcon(row.os, 'shrink-0')}
            {value}
          </div>
        );
      },
    },
  },
  {
    title: 'pages.monitor.logininfo.result',
    field: 'status',
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_COMMON_STATUS);
      },
    },
  },
  {
    title: 'pages.monitor.logininfo.msg',
    field: 'msg',
  },
  {
    title: 'pages.monitor.logininfo.date',
    field: 'loginTime',
    width: 160,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 150,
  },
];
