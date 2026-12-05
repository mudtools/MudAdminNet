import type { User } from '@/api/system/user/model';
import type { VxeGridProps } from 'vxe-table';

import { UserInfoCell } from '@/components';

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
    title: 'pages.system.roleAssign.userAccount',
    field: 'userName',
    minWidth: 120,
  },
  {
    title: 'pages.system.roleAssign.userInfo',
    field: 'nickName',
    align: 'left',
    minWidth: 200,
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
];
