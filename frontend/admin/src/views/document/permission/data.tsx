import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    field: 'name',
    title: 'pages.document.permission.name',
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: 'pages.document.permission.code', width: 150 },
  {
    field: 'categoryName',
    title: 'pages.document.permission.category',
    width: 140,
  },
  {
    field: 'ownerName',
    title: 'pages.document.permission.owner',
    width: 120,
    slots: { default: 'ownerName' },
  },
  {
    field: 'status',
    title: 'pages.common.status',
    width: 100,
    slots: { default: 'status' },
    resizable: false,
  },
  {
    field: 'updateTime',
    title: 'pages.document.permission.updateTime',
    width: 170,
    slots: { default: 'updateTime' },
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
