import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { DictEnum } from '@mud/foundation';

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
    width: 60,
    align: 'center',
  },
  {
    title: 'pages.system.config.name',
    field: 'configName',
    align: 'left',
    minWidth: 240,
  },
  {
    title: 'pages.system.config.key',
    field: 'configKey',
    minWidth: 240,
  },
  {
    title: 'pages.system.config.value',
    field: 'configValue',
    minWidth: 240,
  },
  {
    title: 'pages.system.config.remark',
    field: 'remark',
    align: 'left',
    showOverflow: true,
    minWidth: 240,
  },
  {
    title: 'pages.system.config.builtin',
    field: 'configType',
    width: 80,
    align: 'center',
    slots: {
      default: ({ row }) => {
        return renderDict(row.configType, DictEnum.SYS_YES_NO);
      },
    },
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
