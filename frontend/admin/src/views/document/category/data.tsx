import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    field: 'name',
    title: 'pages.document.category.name',
    treeNode: true,
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: 'pages.document.category.code', width: 160 },
  {
    field: 'color',
    title: 'pages.document.category.color',
    width: 100,
    slots: { default: 'color' },
    resizable: false,
  },
  {
    field: 'icon',
    title: 'pages.document.category.icon',
    width: 190,
    slots: { default: 'icon' },
  },
  {
    field: 'sort',
    title: 'pages.document.category.sort',
    width: 80,
    resizable: false,
  },
  {
    field: 'description',
    title: 'pages.document.category.description',
    minWidth: 200,
    slots: { default: 'description' },
  },
  {
    field: 'updateTime',
    title: 'pages.document.category.updateTime',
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
