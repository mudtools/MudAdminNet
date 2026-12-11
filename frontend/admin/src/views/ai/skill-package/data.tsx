import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

/**
 * 技能包表格列：状态 / 资源数 / 版本数 / 操作依赖页面内渲染逻辑，走模板插槽。
 * 列表行是按名称聚合后的最新版本，真分页（后端 PageResult）。
 */
export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 48 },
  {
    align: 'center',
    title: 'pages.ai.skillPackage.columnSeq',
    type: 'seq',
    width: 60,
  },
  {
    field: 'name',
    minWidth: 180,
    showOverflow: 'tooltip',
    title: 'pages.ai.skillPackage.columnName',
  },
  {
    align: 'center',
    field: 'version',
    title: 'pages.ai.skillPackage.columnVersion',
    width: 90,
  },
  {
    field: 'description',
    minWidth: 220,
    showOverflow: 'tooltip',
    title: 'pages.ai.skillPackage.columnDescription',
  },
  {
    align: 'center',
    field: 'resources',
    slots: { default: 'resources' },
    title: 'pages.ai.skillPackage.columnResources',
    width: 100,
  },
  {
    align: 'center',
    field: 'versionCount',
    title: 'pages.ai.skillPackage.columnVersionCount',
    width: 90,
  },
  {
    align: 'center',
    field: 'status',
    slots: { default: 'status' },
    title: 'pages.ai.skillPackage.columnStatus',
    width: 100,
  },
  {
    field: 'createTime',
    formatter: dateCell,
    title: 'pages.ai.skillPackage.columnCreateTime',
    width: 170,
  },
  {
    align: 'center',
    field: 'action',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 260,
  },
];
