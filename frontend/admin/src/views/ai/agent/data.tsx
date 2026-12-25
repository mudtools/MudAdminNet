import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { dateCell } from '@mud/foundation';

/** 适用端展示名（与后端 admin/biz/app 对齐）；表格与卡片共用，避免两处维护 */
export function domainLabels(value?: null | string) {
  const labels: Record<string, string> = {
    admin: $t('pages.ai.agent.domainAdmin'),
    app: $t('pages.ai.agent.domainApp'),
    biz: $t('pages.ai.agent.domainBiz'),
  };
  return (value ?? 'admin')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean)
    .map((item) => labels[item] ?? item);
}

/** 状态 / 适用端 / 已发布版本 / 操作依赖页面内渲染逻辑，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: 'pages.common.serial', width: 60, align: 'center' },
  { field: 'agentKey', minWidth: 180, title: 'pages.ai.agent.agentKey' },
  { field: 'name', minWidth: 160, title: 'pages.ai.agent.name' },
  {
    field: 'description',
    minWidth: 240,
    showOverflow: 'tooltip',
    title: 'pages.ai.agent.description',
  },
  {
    align: 'center',
    field: 'status',
    slots: { default: 'status' },
    title: 'pages.common.status',
    width: 100,
  },
  {
    align: 'center',
    field: 'orchestrationMode',
    slots: { default: 'orchestration' },
    title: 'pages.ai.agent.orchestrationColumn',
    width: 110,
  },
  {
    align: 'center',
    field: 'visibleDomains',
    slots: { default: 'domains' },
    title: 'pages.ai.agent.visibleDomains',
    width: 180,
  },
  {
    align: 'center',
    field: 'publishedVersionNo',
    slots: { default: 'published' },
    title: 'pages.ai.agent.publishedVersion',
    width: 120,
  },
  {
    field: 'updateTime',
    title: 'pages.ai.agent.updateTime',
    width: 180,
    formatter: dateCell,
  },
  {
    align: 'center',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 260,
  },
];
