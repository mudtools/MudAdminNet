import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'left',
  },
  {
    field: 'deptName',
    title: 'pages.system.dept.name',
    treeNode: true,
    minWidth: 240,
    headerAlign: 'center',
    align: 'left',
  },
  {
    field: 'deptCategory',
    title: 'pages.system.dept.category',
    minWidth: 120,
    headerAlign: 'center',
    align: 'left',
  },
  {
    field: 'createTime',
    title: 'pages.common.createTime',
    width: 160,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'orderNum',
    title: 'pages.common.order',
    resizable: false,
    align: 'center',
    width: 90,
  },
  {
    field: 'status',
    title: 'pages.common.status',
    resizable: false,
    align: 'center',
    width: 90,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_NORMAL_DISABLE);
      },
    },
  },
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
