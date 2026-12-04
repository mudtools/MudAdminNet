import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

/** 知识库名称 / 模型 / 文档 / 状态 / 引用 / 操作依赖行内复杂渲染，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  {
    title: '知识库',
    field: 'name',
    minWidth: 220,
    slots: { default: 'name' },
  },
  {
    title: '所有者',
    field: 'ownerName',
    width: 130,
    slots: { default: 'owner' },
  },
  {
    title: 'Embedding 模型',
    field: 'embeddingModelName',
    minWidth: 200,
    slots: { default: 'model' },
  },
  {
    title: '文档',
    field: 'documentCount',
    width: 150,
    slots: { default: 'documents' },
  },
  {
    title: '状态',
    field: 'status',
    width: 100,
    align: 'center',
    slots: { default: 'status' },
  },
  {
    title: '引用',
    field: 'publishedReferenceCount',
    width: 140,
    align: 'center',
    slots: { default: 'referenced' },
  },
  {
    title: '更新时间',
    field: 'updateTime',
    width: 170,
    formatter: dateCell,
  },
  {
    title: '操作',
    field: 'action',
    fixed: 'right',
    width: 210,
    resizable: false,
    slots: { default: 'action' },
  },
];
