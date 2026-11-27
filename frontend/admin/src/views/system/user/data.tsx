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
    title: '序号',
    width: 50,
    align: 'center',
  },
  {
    field: 'userName',
    title: '用户账号',
    headerAlign: 'center',
    align: 'left',
    minWidth: 100,
  },
  {
    title: '用户信息',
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
    title: '所属部门',
    minWidth: 240,
    headerAlign: 'center',
    align: 'left',
  },
  {
    field: 'managerName',
    title: '直属上级',
    minWidth: 120,
    headerAlign: 'center',
    align: 'left',
  },
  {
    field: 'createTime',
    title: '创建时间',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'status',
    title: '状态',
    slots: { default: 'status' },
    width: 100,
    align: 'center',
    resizable: false,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
