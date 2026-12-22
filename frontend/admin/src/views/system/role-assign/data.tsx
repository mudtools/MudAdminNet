import type { User } from '@/api/system/user/model';
import type { VxeGridProps } from 'vxe-table';

import { UserInfoCell } from '@/components';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.roleAssign.userAccount',
    field: 'userName',
    minWidth: 100,
  },
  {
    title: 'pages.system.roleAssign.userInfo',
    field: 'nickName',
    align: 'left',
    minWidth: 160,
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
    field: 'action',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 100,
  },
];
