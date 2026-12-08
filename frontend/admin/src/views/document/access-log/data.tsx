import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    field: 'createTime',
    title: 'pages.document.accessLog.accessTime',
    width: 180,
    slots: { default: 'createTime' },
  },
  {
    field: 'documentName',
    title: 'pages.document.accessLog.document',
    minWidth: 240,
    slots: { default: 'documentName' },
  },
  {
    field: 'action',
    title: 'pages.document.accessLog.action',
    width: 110,
    slots: { default: 'action' },
  },
  {
    field: 'userName',
    title: 'pages.document.accessLog.operator',
    width: 150,
    slots: { default: 'userName' },
  },
  {
    field: 'ip',
    title: 'pages.document.accessLog.ip',
    width: 150,
  },
  {
    field: 'userAgent',
    title: 'pages.document.accessLog.userAgent',
    minWidth: 220,
    slots: { default: 'userAgent' },
  },
];
