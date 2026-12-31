import type { VxeGridProps } from 'vxe-table';

/** 自动任务列：名称与最近结果需多行展示，关闭溢出裁剪 */
export const autoTaskColumns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    field: 'jobName',
    title: 'pages.ai.agentRun.autoTask.columnName',
    minWidth: 180,
    showOverflow: false,
    slots: { default: 'name' },
  },
  {
    field: 'agentName',
    title: 'pages.ai.agentRun.autoTask.columnAgent',
    width: 170,
    slots: { default: 'agent' },
  },
  {
    field: 'schedule',
    title: 'pages.ai.agentRun.autoTask.columnSchedule',
    width: 170,
    slots: { default: 'schedule' },
  },
  {
    field: 'status',
    title: 'pages.ai.agentRun.autoTask.columnStatus',
    width: 130,
    slots: { default: 'status' },
  },
  {
    field: 'nextFireTime',
    title: 'pages.ai.agentRun.autoTask.columnNextFireTime',
    width: 170,
    slots: { default: 'nextFireTime' },
  },
  {
    field: 'lastRun',
    title: 'pages.ai.agentRun.autoTask.columnLastRun',
    width: 230,
    showOverflow: false,
    slots: { default: 'lastRun' },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 320,
  },
];
