import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 45, align: 'center', resizable: false },
  { type: 'seq', title: '序号', width: 60, align: 'center' },
  {
    field: 'name',
    title: '文档名称',
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: '业务编号', width: 150 },
  {
    field: 'fileSize',
    title: '大小',
    width: 100,
    slots: { default: 'fileSize' },
    resizable: false,
  },
  { field: 'categoryName', title: '分类', width: 130 },
  {
    field: 'ownerName',
    title: '创建人',
    width: 120,
    slots: { default: 'ownerName' },
  },
  {
    field: 'deletedByName',
    title: '删除人',
    width: 120,
    slots: { default: 'deletedByName' },
  },
  {
    field: 'deletedTime',
    title: '删除时间',
    width: 170,
    slots: { default: 'deletedTime' },
  },
  {
    field: 'action',
    title: '操作',
    width: 'auto',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
  },
];
