import type { VxeGridProps } from 'vxe-table';

import { DictEnum } from '@/constants';
import { dateCell } from '@/utils';
import { renderDict } from '@/utils/render';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 50,
    align: 'center',
  },
  {
    title: '岗位编码',
    field: 'postCode',
  },
  {
    title: '类别编码',
    field: 'postCategory',
  },
  {
    title: '岗位名称',
    field: 'postName',
  },
  {
    title: '排序',
    field: 'postSort',
  },
  {
    title: '状态',
    field: 'status',
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_NORMAL_DISABLE);
      },
    },
  },
  {
    title: '创建时间',
    field: 'createTime',
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 'auto',
  },
];
