import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 60, align: 'center' },
  {
    field: 'name',
    title: '分类名称',
    treeNode: true,
    minWidth: 220,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'code', title: '编码', width: 160 },
  {
    field: 'color',
    title: '颜色',
    width: 100,
    slots: { default: 'color' },
    resizable: false,
  },
  {
    field: 'icon',
    title: '图标',
    width: 190,
    slots: { default: 'icon' },
  },
  { field: 'sort', title: '排序', width: 80, resizable: false },
  {
    field: 'description',
    title: '描述',
    minWidth: 200,
    slots: { default: 'description' },
  },
  {
    field: 'updateTime',
    title: '更新时间',
    width: 170,
    slots: { default: 'updateTime' },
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
