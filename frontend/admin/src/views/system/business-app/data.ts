import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

type ScopeSummary = { scopeType: string };

function summarizeScopes(scopes: ScopeSummary[]) {
  if (scopes.some((scope) => scope.scopeType === 'All')) {
    return '全部用户';
  }
  const labels: Record<string, string> = {
    Dept: '部门',
    Role: '角色',
    User: '用户',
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
  { label: '草稿', value: 'draft' },
  { label: '已发布', value: 'published' },
  { label: '已下架', value: 'offline' },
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
    title: '序号',
    width: 60,
    align: 'center',
  },
  {
    title: '应用编码',
    field: 'code',
    minWidth: 160,
  },
  {
    title: '应用名称',
    field: 'name',
    minWidth: 160,
  },
  {
    title: '负责人',
    field: 'ownerUserId',
    width: 140,
    slots: { default: 'owner' },
  },
  {
    title: '状态',
    field: 'status',
    width: 100,
    align: 'center',
    slots: { default: 'status' },
  },
  {
    title: '关联菜单',
    field: 'menuIds',
    width: 100,
    align: 'center',
    slots: { default: 'menus' },
  },
  {
    title: '可见范围',
    field: 'scopes',
    minWidth: 160,
    slots: { default: 'scopes' },
  },
  {
    title: '更新时间',
    field: 'updateTime',
    width: 160,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 'auto',
  },
];
