import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 45, align: 'center', resizable: false },
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    field: 'name',
    title: 'pages.document.recycle.name',
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: 'pages.document.recycle.code', width: 150 },
  {
    field: 'fileSize',
    title: 'pages.document.recycle.size',
    width: 100,
    slots: { default: 'fileSize' },
    resizable: false,
  },
  {
    field: 'categoryName',
    title: 'pages.document.recycle.category',
    width: 130,
  },
  {
    field: 'ownerName',
    title: 'pages.document.recycle.createdBy',
    width: 120,
    slots: { default: 'ownerName' },
  },
  {
    field: 'deletedByName',
    title: 'pages.document.recycle.deletedBy',
    width: 120,
    slots: { default: 'deletedByName' },
  },
  {
    field: 'deletedTime',
    title: 'pages.document.recycle.deletedTime',
    width: 170,
    slots: { default: 'deletedTime' },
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
