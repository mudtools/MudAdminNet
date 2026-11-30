import type { VxeGridProps } from 'vxe-table';

import { Space, Tag } from 'antdv-next';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  { type: 'seq', title: '序号', width: 50, align: 'center' },
  { title: '服务名称', field: 'name', width: 140 },
  {
    title: '端点',
    field: 'endpoint',
    width: 260,
    minWidth: 180,
    showOverflow: true,
  },
  {
    title: '说明',
    field: 'description',
    width: 180,
    showOverflow: true,
  },
  {
    title: '请求头名称',
    field: 'headerNames',
    width: 210,
    slots: {
      default: ({ row }) => {
        const names = (row.headerNames ?? []) as string[];
        if (names.length === 0) {
          return <span class="text-muted-foreground">无</span>;
        }
        const visibleNames = names.slice(0, 3);
        return (
          <Space size={4} wrap>
            {visibleNames.map((name) => (
              <Tag key={name}>{name}</Tag>
            ))}
            {names.length > visibleNames.length ? (
              <Tag>+{names.length - visibleNames.length}</Tag>
            ) : null}
          </Space>
        );
      },
    },
  },
  { title: '状态', field: 'status', width: 80, slots: { default: 'status' } },
  { title: '版本', field: 'version', width: 70, align: 'center' },
  {
    field: 'action',
    fixed: 'right',
    resizable: false,
    slots: { default: 'action' },
    title: '操作',
    width: 230,
  },
];
