import type { VxeGridProps } from 'vxe-table';

/** 模型 / 场景 / 失败 / 成功率 / Token / 平均耗时依赖行内渲染逻辑，走模板插槽 */
export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    field: 'modelKey',
    minWidth: 240,
    slots: { default: 'model' },
    title: 'pages.ai.usage.model',
  },
  {
    field: 'scene',
    slots: { default: 'scene' },
    title: 'pages.ai.usage.scene',
    width: 110,
  },
  { field: 'calls', title: 'pages.ai.usage.calls', width: 100 },
  {
    field: 'failures',
    slots: { default: 'failures' },
    title: 'pages.ai.usage.failures',
    width: 100,
  },
  {
    field: 'successRate',
    slots: { default: 'successRate' },
    title: 'pages.ai.usage.successRate',
    width: 120,
  },
  {
    field: 'tokens',
    slots: { default: 'tokens' },
    title: 'pages.ai.usage.tokens',
    width: 180,
  },
  {
    field: 'avgDurationMs',
    slots: { default: 'duration' },
    title: 'pages.ai.usage.avgDuration',
    width: 130,
  },
  {
    field: 'action',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 90,
    align: 'center',
  },
];
