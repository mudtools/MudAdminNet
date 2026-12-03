import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 60, align: 'center' },
  {
    field: 'documentName',
    title: '文档',
    minWidth: 200,
    align: 'left',
    slots: { default: 'documentName' },
  },
  { field: 'categoryName', title: '分类', width: 130 },
  {
    field: 'createByName',
    title: '分享人',
    width: 120,
    slots: { default: 'createByName' },
  },
  {
    field: 'shareCode',
    title: '分享码',
    width: 150,
    slots: { default: 'shareCode' },
  },
  {
    field: 'link',
    title: '链接',
    width: 120,
    slots: { default: 'link' },
    resizable: false,
  },
  {
    field: 'password',
    title: '提取码',
    width: 90,
    slots: { default: 'password' },
    resizable: false,
  },
  {
    field: 'visitCount',
    title: '访问次数',
    width: 110,
    slots: { default: 'visitCount' },
    resizable: false,
  },
  {
    field: 'expireTime',
    title: '过期时间',
    width: 170,
    slots: { default: 'expireTime' },
  },
  {
    field: 'status',
    title: '状态',
    width: 110,
    slots: { default: 'status' },
    resizable: false,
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
