import type { User } from '@/api/system/user/model';
import type { VxeGridProps } from 'vxe-table';

import { UserInfoCell } from '@/components';
import { dateCell } from '@mud/foundation';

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
    field: 'userName',
    title: 'pages.system.user.account',
    headerAlign: 'center',
    align: 'left',
    minWidth: 100,
  },
  {
    title: 'pages.system.user.info',
    field: 'nickName',
    headerAlign: 'center',
    align: 'left',
    minWidth: 150,
    slots: {
      default: ({ row }: { row: User }) => {
        return (
          <UserInfoCell
            avatar={row.avatarUrl}
            subtitle={row.phoneNumber}
            title={row.nickName}
          />
        );
      },
    },
  },
  {
    field: 'deptName',
    title: 'pages.system.user.dept',
    minWidth: 240,
    headerAlign: 'center',
    align: 'left',
    // 主部门 + 兼职标签（读侧回填 partTimeDeptNames）
    slots: { default: 'dept' },
  },
  {
    field: 'managerName',
    title: 'pages.system.user.manager',
    minWidth: 120,
    headerAlign: 'center',
    align: 'left',
  },
  {
    field: 'createTime',
    title: 'pages.common.createTime',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'status',
    title: 'pages.common.status',
    slots: { default: 'status' },
    width: 100,
    align: 'center',
    resizable: false,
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
