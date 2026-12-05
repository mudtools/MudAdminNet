import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    field: 'name',
    title: 'pages.document.tag.name',
    minWidth: 180,
    align: 'left',
    slots: { default: 'name' },
  },
  {
    field: 'color',
    title: 'pages.document.tag.color',
    width: 140,
    slots: { default: 'color' },
    resizable: false,
  },
  {
    field: 'useCount',
    title: 'pages.document.tag.useCount',
    width: 110,
    resizable: false,
  },
  {
    field: 'createTime',
    title: 'pages.document.tag.createTime',
    width: 170,
    slots: { default: 'createTime' },
  },
  {
    field: 'updateTime',
    title: 'pages.document.tag.updateTime',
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
