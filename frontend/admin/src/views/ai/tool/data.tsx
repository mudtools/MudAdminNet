import type { VxeGridProps } from 'vxe-table';

import { Tag } from 'antdv-next';

/** 「可见范围」「操作」依赖页面内的角色数据与权限指令，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 60, align: 'center' },
  { title: '工具名', field: 'name', minWidth: 200, showOverflow: true },
  { title: '说明', field: 'description', minWidth: 320, showOverflow: true },
  { title: '来源', field: 'source', width: 100, align: 'center' },
  {
    title: '可见范围',
    field: 'roleIds',
    minWidth: 220,
    slots: { default: 'roles' },
  },
  {
    title: '类型',
    field: 'requiresGrant',
    width: 100,
    align: 'center',
    slots: {
      default: ({ row }) => (
        <Tag color={row.requiresGrant ? 'orange' : 'green'}>
          {row.requiresGrant ? '需授权' : '内置'}
        </Tag>
      ),
    },
  },
  {
    title: '操作',
    field: 'action',
    fixed: 'right',
    width: 120,
    resizable: false,
    slots: { default: 'action' },
  },
];
