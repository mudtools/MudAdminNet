import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { Tag } from 'antdv-next';

/**
 * authScopeOptions user也会用到
 */
export const authScopeOptions = [
  { color: 'green', label: 'pages.system.role.scope.all', value: '1' },
  { color: 'default', label: 'pages.system.role.scope.custom', value: '2' },
  { color: 'orange', label: 'pages.system.role.scope.dept', value: '3' },
  {
    color: 'cyan',
    label: 'pages.system.role.scope.deptAndChildren',
    value: '4',
  },
  { color: 'error', label: 'pages.system.role.scope.self', value: '5' },
  {
    color: 'default',
    label: 'pages.system.role.scope.deptAndChildrenOrSelf',
    value: '6',
  },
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
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.role.name',
    field: 'roleName',
    minWidth: 120,
  },
  {
    title: 'pages.system.role.key',
    field: 'roleKey',
    minWidth: 120,
    slots: {
      default: ({ row }) => {
        return <Tag color="processing">{row.roleKey}</Tag>;
      },
    },
  },
  {
    title: 'pages.system.role.dataScope',
    field: 'dataScope',
    minWidth: 180,
    slots: {
      default: ({ row }) => {
        const found = authScopeOptions.find(
          (item) => item.value === row.dataScope,
        );
        if (found) {
          return <Tag color={found.color}>{$t(found.label)}</Tag>;
        }
        return <Tag>{row.dataScope}</Tag>;
      },
    },
  },
  {
    title: 'pages.system.role.domains',
    field: 'authorizedDomains',
    minWidth: 190,
    slots: {
      default: ({ row }) => {
        if (row.superAdmin) {
          return <Tag color="gold">{$t('pages.system.role.superAdmin')}</Tag>;
        }
        const domains: string[] = row.authorizedDomains ?? [];
        if (domains.length === 0) {
          return (
            <span class="text-xs opacity-50">
              {$t('pages.system.role.unauthorized')}
            </span>
          );
        }
        return domains.map((domain: string) => (
          <Tag color={domain === 'admin' ? 'blue' : 'green'} key={domain}>
            {domain === 'admin'
              ? $t('pages.common.adminDomain')
              : $t('pages.common.bizDomain')}
          </Tag>
        ));
      },
    },
  },
  {
    title: 'pages.system.role.sort',
    field: 'roleSort',
    resizable: false,
    align: 'center',
    width: 80,
  },
  {
    title: 'pages.common.status',
    field: 'status',
    resizable: false,
    align: 'center',
    width: 80,
    slots: { default: 'status' },
  },
  // {
  //   field: 'createTime',
  //   title: '创建时间',
  //   width: 150,
  //   align: "center",
  //   resizable: false,
  // },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
