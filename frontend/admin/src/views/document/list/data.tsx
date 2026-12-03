import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 45, align: 'center', resizable: false },
  { type: 'seq', title: '序号', width: 60, align: 'center' },
  {
    field: 'name',
    title: '文档名称',
    minWidth: 240,
    align: 'left',
    slots: { default: 'name' },
  },
  { field: 'categoryName', title: '分类', width: 130 },
  {
    field: 'tags',
    title: '标签',
    width: 180,
    slots: { default: 'tags' },
  },
  {
    field: 'knowledgeImports',
    title: '知识库',
    width: 180,
    slots: { default: 'knowledge' },
  },
  {
    field: 'status',
    title: '状态',
    width: 100,
    slots: { default: 'status' },
    resizable: false,
  },
  {
    field: 'fileSize',
    title: '大小',
    width: 100,
    slots: { default: 'fileSize' },
    resizable: false,
  },
  {
    field: 'ownerName',
    title: '所有者',
    width: 120,
    slots: { default: 'ownerName' },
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
