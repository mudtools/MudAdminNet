import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

/** 状态 / 适用端 / 已发布版本 / 操作依赖页面内渲染逻辑，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 60, align: 'center' },
  { field: 'agentKey', minWidth: 180, title: '智能体标识' },
  { field: 'name', minWidth: 160, title: '名称' },
  {
    field: 'description',
    minWidth: 240,
    showOverflow: 'tooltip',
    title: '说明',
  },
  {
    align: 'center',
    field: 'status',
    slots: { default: 'status' },
    title: '状态',
    width: 100,
  },
  {
    align: 'center',
    field: 'visibleDomains',
    slots: { default: 'domains' },
    title: '适用端',
    width: 180,
  },
  {
    align: 'center',
    field: 'publishedVersionNo',
    slots: { default: 'published' },
    title: '已发布版本',
    width: 120,
  },
  { field: 'updateTime', title: '更新时间', width: 180, formatter: dateCell },
  {
    align: 'center',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    width: 260,
  },
];
