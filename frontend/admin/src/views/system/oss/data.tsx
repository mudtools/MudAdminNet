import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.oss.fileName',
    field: 'fileName',
    showOverflow: true,
  },
  {
    title: 'pages.system.oss.originalName',
    field: 'originalName',
    showOverflow: true, 
  },
  {
    title: 'pages.system.oss.fileSuffix',
    field: 'fileSuffix',
    width: 110,
  },
  {
    title: 'pages.system.oss.filePreview',
    field: 'url',
    showOverflow: true,
    slots: { default: 'url' },
  },
  {
    title: 'pages.common.createTime',
    field: 'createTime',
    sortable: true,
    formatter: dateCell,
    width: 150,
  },
  {
    title: 'pages.system.oss.uploader',
    field: 'createByName',
    width: 80,
  },
  {
    title: 'pages.system.oss.serviceProvider',
    field: 'service',
    width: 110,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 'auto',
  },
];
