import type { VxeGridProps } from 'vxe-table';

/** 模型 / 失败 / 成功率 / Token / 平均耗时依赖行内渲染逻辑，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 60, align: 'center' },
  {
    field: 'modelKey',
    minWidth: 240,
    slots: { default: 'model' },
    title: '模型',
  },
  { field: 'calls', title: '调用', width: 100 },
  {
    field: 'failures',
    slots: { default: 'failures' },
    title: '失败',
    width: 100,
  },
  {
    field: 'successRate',
    slots: { default: 'successRate' },
    title: '成功率',
    width: 120,
  },
  {
    field: 'tokens',
    slots: { default: 'tokens' },
    title: 'Token（入 / 出）',
    width: 180,
  },
  {
    field: 'avgDurationMs',
    slots: { default: 'duration' },
    title: '平均耗时',
    width: 130,
  },
];
