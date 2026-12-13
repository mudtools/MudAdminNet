import type { ID } from '@/api/common';
import type { MenuOption } from '@/api/system/menu/model';
import type { VxeGridProps } from 'vxe-table';

import { h } from 'vue';

import { $t } from '@/locales';
import { menuTypes } from '@/views/system/menu/data';
import { VbenIcon } from '@mud/ui/icons';

export interface Permission {
  checked: boolean;
  id: ID;
  label: string;
  /** 权限标识（用于授权树关键词搜索） */
  perms?: string;
}

export interface MenuPermissionOption extends MenuOption {
  permissions: Permission[];
}

export const nodeOptions = [
  {
    get label() {
      return $t('pages.system.role.association');
    },
    value: true,
  },
  {
    get label() {
      return $t('pages.system.role.independent');
    },
    value: false,
  },
];

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    title: 'pages.system.menu.name',
    field: 'label',
    treeNode: true,
    headerAlign: 'left',
    align: 'left',
    width: 230,
  },
  {
    title: 'pages.system.menu.icon',
    field: 'icon',
    width: 80,
    slots: {
      default: ({ row }) => {
        if (row?.icon === '#') {
          return '';
        }
        return (
          <span class={'flex justify-center'}>
            <VbenIcon icon={row.icon} />
          </span>
        );
      },
    },
  },
  {
    title: 'pages.system.menu.menuType',
    field: 'menuType',
    width: 80,
    slots: {
      default: ({ row }) => {
        const current = menuTypes[row.menuType as 'C' | 'F' | 'M'];
        if (!current) {
          return $t('pages.system.menu.types.unknown');
        }
        return (
          <span class="flex items-center justify-center gap-1">
            {h(current.icon, { class: 'size-[18px]' })}
            <span>{current.value}</span>
          </span>
        );
      },
    },
  },
  {
    title: 'pages.system.menu.perms',
    field: 'permissions',
    headerAlign: 'left',
    align: 'left',
    slots: {
      default: 'permissions',
    },
  },
];
