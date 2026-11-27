import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 50,
    align: 'center',
  },
  {
    title: '文件名',
    field: 'fileName',
    showOverflow: true,
  },
  {
    title: '文件原名',
    field: 'originalName',
    showOverflow: true,
  },
  {
    title: '文件拓展名',
    field: 'fileSuffix',
  },
  {
    title: '文件预览',
    field: 'url',
    showOverflow: true,
    slots: { default: 'url' },
  },
  {
    title: '创建时间',
    field: 'createTime',
    sortable: true,
    formatter: dateCell,
  },
  {
    title: '上传人',
    field: 'createByName',
  },
  {
    title: '服务商',
    field: 'service',
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 'auto',
  },
];
