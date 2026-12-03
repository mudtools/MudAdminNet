import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
    { type: 'seq', title: '序号', width: 60, align: 'center' },
  {
    field: 'name',
    title: '标签名称',
    minWidth: 180,
    align: 'left',
    slots: { default: 'name' },
  },
  {
    field: 'color',
    title: '颜色',
    width: 140,
    slots: { default: 'color' },
    resizable: false,
  },
  {
    field: 'useCount',
    title: '使用数量',
    width: 110,
    resizable: false,
  },
  {
    field: 'createTime',
    title: '创建时间',
    width: 170,
    slots: { default: 'createTime' },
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
