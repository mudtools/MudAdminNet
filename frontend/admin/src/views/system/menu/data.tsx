import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';
import { VbenIcon } from '@mud/ui/icons';

/**
 * 业务应用筛选里"未归属任何应用"的哨兵值。
 * 后端 businessAppId 为数值主键，用字符串哨兵不会与真实 ID 冲突。
 */
export const MENU_APP_UNASSIGNED = 'unassigned';

// （M目录 C菜单 F按钮）
export const menuTypes = {
  C: {
    icon: <span class="icon-[material-symbols--menu]"></span>,
    get value() {
      return $t('pages.system.menu.types.menu');
    },
  },
  F: {
    icon: <span class="icon-[mdi--button-pointer]"></span>,
    get value() {
      return $t('pages.system.menu.types.button');
    },
  },
  M: {
    icon: <span class="icon-[flat-color-icons--folder]"></span>,
    get value() {
      return $t('pages.system.menu.types.directory');
    },
  },
};

export const columns: VxeGridProps['columns'] = [
  {
    title: 'pages.system.menu.name',
    field: 'menuName',
    treeNode: true,
    width: 200,
    // 层级更明显显示
    align: 'left',
    slots: {
      // 需要i18n支持 否则返回原始值
      default: ({ row }) => (
        <div class="flex items-center gap-2">
          <span class={'flex justify-center'}>
            <VbenIcon icon={row.icon} />
          </span>
          {$t(row.i18nKey || row.menuName)}
        </div>
      ),
    },
  },
  {
    // 一行同时回答"哪个端 / 哪个业务应用 / 是否 APP 入口"，避免进明细才知道归属
    title: 'pages.system.menu.domainApp',
    field: 'businessAppId',
    width: 200,
    slots: {
      default: 'app',
    },
  },
  {
    title: 'pages.common.order',
    field: 'orderNum',
    width: 120,
  },
  {
    title: 'pages.system.menu.type',
    field: 'menuType',
    width: 150,
    slots: {
      default: ({ row }) => {
        const current = menuTypes[row.menuType as 'C' | 'F' | 'M'];
        if (!current) {
          return $t('pages.system.menu.types.unknown');
        }
        return (
          <span class="flex items-center justify-center gap-1">
            {current.icon}
            <span>{current.value}</span>
          </span>
        );
      },
    },
  },
  {
    title: 'pages.system.menu.perms',
    field: 'perms',
  },
  {
    title: 'pages.system.menu.component',
    field: 'component',
  },
  {
    title: 'pages.common.status',
    field: 'status',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_NORMAL_DISABLE);
      },
    },
  },
  {
    title: 'pages.system.menu.visible',
    field: 'visible',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.visible, DictEnum.SYS_SHOW_HIDE);
      },
    },
  },
  {
    title: 'pages.common.createTime',
    field: 'createTime',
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
