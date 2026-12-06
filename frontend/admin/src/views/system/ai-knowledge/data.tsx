import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

/** 知识库名称 / 模型 / 文档 / 状态 / 引用 / 操作依赖行内复杂渲染，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  {
    title: 'pages.system.aiKnowledge.listTitle',
    field: 'name',
    minWidth: 220,
    slots: { default: 'name' },
  },
  {
    title: 'pages.system.aiKnowledge.owner',
    field: 'ownerName',
    width: 130,
    slots: { default: 'owner' },
  },
  {
    title: 'pages.system.aiKnowledge.embeddingModel',
    field: 'embeddingModelName',
    minWidth: 200,
    slots: { default: 'model' },
  },
  {
    title: 'pages.system.aiKnowledge.documents',
    field: 'documentCount',
    width: 150,
    slots: { default: 'documents' },
  },
  {
    title: 'pages.common.status',
    field: 'status',
    width: 100,
    align: 'center',
    slots: { default: 'status' },
  },
  {
    title: 'pages.system.aiKnowledge.references',
    field: 'publishedReferenceCount',
    width: 140,
    align: 'center',
    slots: { default: 'referenced' },
  },
  {
    title: 'pages.system.aiKnowledge.updateTime',
    field: 'updateTime',
    width: 170,
    formatter: dateCell,
  },
  {
    title: 'pages.common.action',
    field: 'action',
    fixed: 'right',
    width: 210,
    resizable: false,
    slots: { default: 'action' },
  },
];
