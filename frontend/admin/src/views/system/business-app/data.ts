import type { BusinessApp } from '@/api/system/business-app/model';
import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { dateCell } from '@mud/foundation';

/** 批量与单行共用同一可删规则：未发布或已下架且无关联菜单 */
export function canDeleteBusinessApp(
  row: Pick<BusinessApp, 'menuIds' | 'status'>,
) {
  return (
    (row.status === 'draft' || row.status === 'offline') &&
    (row.menuIds?.length ?? 0) === 0
  );
}

type ScopeSummary = { scopeType: string };

function summarizeScopes(scopes: ScopeSummary[]) {
  if (scopes.some((scope) => scope.scopeType === 'All')) {
    return $t('pages.system.businessApp.allUsers');
  }
  const labels: Record<string, string> = {
    Dept: $t('pages.system.businessApp.dept'),
    Role: $t('pages.system.businessApp.role'),
    User: $t('pages.system.businessApp.user'),
  };
  const counts = new Map<string, number>();
  for (const scope of scopes) {
    counts.set(scope.scopeType, (counts.get(scope.scopeType) ?? 0) + 1);
  }
  return (
    [...counts.entries()]
      .map(([type, count]) => `${labels[type] ?? type} ${count}`)
      .join(' · ') || '-'
  );
}

export { summarizeScopes };

export const statusOptions = [
  { label: 'pages.system.businessApp.draft', value: 'draft' },
  { label: 'pages.system.businessApp.published', value: 'published' },
  { label: 'pages.system.businessApp.offline', value: 'offline' },
];

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    title: 'pages.system.businessApp.code',
    field: 'code',
    minWidth: 160,
  },
  {
    title: 'pages.system.businessApp.name',
    field: 'name',
    minWidth: 160,
  },
  {
    title: 'pages.system.businessApp.owner',
    field: 'ownerUserId',
    width: 140,
    slots: { default: 'owner' },
  },
  {
    title: 'pages.common.status',
    field: 'status',
    width: 100,
    align: 'center',
    slots: { default: 'status' },
  },
  {
    title: 'pages.system.businessApp.menus',
    field: 'menuIds',
    width: 100,
    align: 'center',
    slots: { default: 'menus' },
  },
  {
    title: 'pages.system.businessApp.scopes',
    field: 'scopes',
    minWidth: 160,
    slots: { default: 'scopes' },
  },
  {
    title: 'pages.system.businessApp.updateTime',
    field: 'updateTime',
    width: 160,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 'auto',
  },
];
