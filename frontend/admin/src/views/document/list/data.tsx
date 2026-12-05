import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 45, align: 'center', resizable: false },
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    field: 'name',
    title: 'pages.document.list.name',
    minWidth: 240,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'categoryName', title: 'pages.document.list.category', width: 130 },
  {
    field: 'tags',
    title: 'pages.document.list.tags',
    width: 180,
    slots: { default: 'tags' },
  },
  {
    field: 'knowledgeImports',
    title: 'pages.document.list.knowledge',
    width: 180,
    slots: { default: 'knowledge' },
  },
  {
    field: 'status',
    title: 'pages.common.status',
    width: 100,
    slots: { default: 'status' },
    resizable: false,
  },
  {
    field: 'fileSize',
    title: 'pages.document.list.size',
    width: 100,
    slots: { default: 'fileSize' },
    resizable: false,
  },
  {
    field: 'ownerName',
    title: 'pages.document.list.owner',
    width: 120,
    slots: { default: 'ownerName' },
  },
  {
    field: 'updateTime',
    title: 'pages.document.list.updateTime',
    width: 170,
    slots: { default: 'updateTime' },
  },
  {
    field: 'action',
    title: 'pages.common.action',
    width: 230,
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
  },
];
