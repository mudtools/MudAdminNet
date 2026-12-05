import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    field: 'documentName',
    title: 'pages.document.share.document',
    minWidth: 200,
    align: 'left',
    slots: { default: 'documentName' },
  },
  { field: 'categoryName', title: 'pages.document.share.category', width: 130 },
  {
    field: 'createByName',
    title: 'pages.document.share.sharer',
    width: 120,
    slots: { default: 'createByName' },
  },
  {
    field: 'shareCode',
    title: 'pages.document.share.shareCode',
    width: 150,
    slots: { default: 'shareCode' },
  },
  {
    field: 'link',
    title: 'pages.document.share.link',
    width: 120,
    slots: { default: 'link' },
    resizable: false,
  },
  {
    field: 'password',
    title: 'pages.document.share.password',
    width: 90,
    slots: { default: 'password' },
    resizable: false,
  },
  {
    field: 'visitCount',
    title: 'pages.document.share.visitCount',
    width: 110,
    slots: { default: 'visitCount' },
    resizable: false,
  },
  {
    field: 'expireTime',
    title: 'pages.document.share.expireTime',
    width: 170,
    slots: { default: 'expireTime' },
  },
  {
    field: 'status',
    title: 'pages.common.status',
    width: 110,
    slots: { default: 'status' },
    resizable: false,
  },
  {
    field: 'action',
    title: 'pages.common.action',
    width: 'auto',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
  },
];
