import type { JobInfo } from '@/api/monitor/job/model';
import type { VxeGridProps } from 'vxe-table';

export const columns: VxeGridProps['columns'] = [
  { title: '执行器', field: 'name', minWidth: 220 },
  { title: '分组', field: 'group', width: 120 },
  { title: '说明', field: 'description', minWidth: 220 },
  { title: '重试次数', field: 'maxRetryTimes', width: 110 },
  { title: '重试间隔(秒)', field: 'retryInterval', width: 130 },
  {
    title: '调度状态',
    field: 'scheduled',
    width: 140,
    slots: {
      default: ({ row }: { row: JobInfo }) =>
        row.scheduled ? (
          <span class="text-primary">已登记触发器</span>
        ) : (
          <span class="text-gray-400">仅手动触发</span>
        ),
    },
  },
  {
    field: 'action',
    fixed: 'right',
    title: '操作',
    resizable: false,
    slots: { default: 'action' },
    width: 160,
  },
];
