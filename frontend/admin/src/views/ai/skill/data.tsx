import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

/**
 * 技能表格列：行 = 技能资产 + 最新版本摘要；
 * 状态 / 资源数 / 活动引用 / 操作依赖页面插槽。
 */
export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 48 },
  {
    align: 'center',
    title: 'pages.ai.skill.columnSeq',
    type: 'seq',
    width: 60,
  },
  {
    field: 'name',
    minWidth: 170,
    showOverflow: 'tooltip',
    title: 'pages.ai.skill.columnName',
  },
  {
    align: 'center',
    field: 'latestVersionNo',
    title: 'pages.ai.skill.columnVersion',
    width: 90,
  },
  {
    field: 'description',
    minWidth: 220,
    showOverflow: 'tooltip',
    title: 'pages.ai.skill.columnDescription',
  },
  {
    align: 'center',
    field: 'resourceCount',
    title: 'pages.ai.skill.columnResources',
    width: 90,
  },
  {
    align: 'center',
    field: 'versionCount',
    title: 'pages.ai.skill.columnVersionCount',
    width: 90,
  },
  {
    align: 'center',
    field: 'activeReferenceCount',
    title: 'pages.ai.skill.columnReferences',
    width: 100,
  },
  {
    align: 'center',
    field: 'status',
    slots: { default: 'status' },
    title: 'pages.ai.skill.columnStatus',
    width: 100,
  },
  {
    field: 'updateTime',
    formatter: dateCell,
    title: 'pages.ai.skill.columnUpdateTime',
    width: 170,
  },
  {
    align: 'center',
    field: 'action',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 240,
  },
];
