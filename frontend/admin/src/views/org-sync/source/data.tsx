import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { dateCell } from '@mud/foundation';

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
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.orgSync.displayName',
    field: 'displayName',
    minWidth: 200,
    align: 'left',
    headerAlign: 'center',
    slots: {
      default: ({ row }) => (
        <div class="flex items-center gap-2">
          <a-tag color="blue">{row.source}</a-tag>
          <span
            class="overflow-hidden text-ellipsis whitespace-nowrap"
            title={row.displayName}
          >
            {row.displayName}
          </span>
        </div>
      ),
    },
  },
  {
    title: 'pages.system.orgSync.keyName',
    field: 'keyName',
    minWidth: 140,
    align: 'left',
    headerAlign: 'center',
  },
  {
    title: 'pages.system.orgSync.scope',
    field: 'syncDepts',
    width: 150,
    align: 'center',
    slots: {
      default: ({ row }) => (
        <div class="flex justify-center gap-2">
          <a-tag color="green" v-if={row.syncDepts}>
            {$t('pages.system.orgSync.syncDepts')}
          </a-tag>
          <a-tag color="geekblue" v-if={row.syncUsers}>
            {$t('pages.system.orgSync.syncUsers')}
          </a-tag>
        </div>
      ),
    },
  },
  {
    title: 'pages.system.orgSync.enabled',
    field: 'enabled',
    width: 90,
    align: 'center',
    slots: {
      default: ({ row }) =>
        row.enabled ? (
          <a-tag color="success">{$t('pages.common.enable')}</a-tag>
        ) : (
          <a-tag color="default">{$t('pages.common.disable')}</a-tag>
        ),
    },
  },
  {
    field: 'updateTime',
    title: 'pages.system.orgSync.updateTime',
    width: 160,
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
