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
    title: '序号',
    width: 60,
    align: 'center',
  },
  {
    title: '参数名称',
    field: 'configName',
    align: 'left',
    minWidth: 240,
  },
  {
    title: '参数键名',
    field: 'configKey',
    minWidth: 240,
  },
  {
    title: '参数键值',
    field: 'configValue',
    minWidth: 240,
  },
  {
    title: '备注信息',
    field: 'remark',
    align: 'left',
    showOverflow: true,
    minWidth: 240,
  },
  {
    title: '内置',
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
    title: '操作',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
