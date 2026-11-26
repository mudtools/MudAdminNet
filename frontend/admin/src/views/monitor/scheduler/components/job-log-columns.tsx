import type { VxeGridProps } from 'vxe-table';

import { DictEnum } from '@/constants';
import { dateCell } from '@/utils';
import { renderDict } from '@/utils/render';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 60,
    align: 'center',
  },
  { field: 'jobName', title: '任务名称', minWidth: 140 },
  { field: 'jobGroup', title: '任务分组', width: 100 },
  { field: 'executorName', title: '执行器', minWidth: 140 },
  {
    field: 'logType',
    title: '日志类型',
    width: 110,
    formatter: ({ cellValue }) =>
      cellValue === 'misfire' ? 'misfire 补偿' : '执行',
  },
  {
    field: 'status',
    title: '执行状态',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_COMMON_STATUS);
      },
    },
  },
  { field: 'jobMessage', title: '执行消息', minWidth: 180 },
  {
    field: 'startTime',
    title: '开始时间',
    sortable: true,
    width: 170,
    formatter: dateCell,
  },
  {
    field: 'costTime',
    title: '执行耗时',
    sortable: true,
    width: 110,
    formatter({ cellValue }) {
      return `${cellValue} ms`;
    },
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
