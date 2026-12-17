import type { AiUsageDimension } from '@/api/ai/usage/model';
import type { VxeGridProps } from 'vxe-table';

/**
 * 用量汇总列：第一列随聚合维度切换（模型 / 用户 / 部门），其余指标列共用。
 * 走模板插槽的列依赖行内渲染逻辑，维度不同只是第一列取值的差别。
 */
export function usageColumns(
  dimension: AiUsageDimension,
  t: (key: string) => string,
): VxeGridProps['columns'] {
  const targetColumn =
    dimension === 'user'
      ? {
          field: 'userId',
          minWidth: 240,
          slots: { default: 'target' },
          title: t('pages.ai.usage.columnUser'),
        }
      : dimension === 'dept'
        ? {
            field: 'deptId',
            minWidth: 240,
            slots: { default: 'target' },
            title: t('pages.ai.usage.columnDept'),
          }
        : {
            field: 'modelKey',
            minWidth: 240,
            slots: { default: 'model' },
            title: t('pages.ai.usage.model'),
          };

  return [
    {
      type: 'seq',
      title: t('pages.common.serial'),
      width: 60,
      align: 'center',
    },
    targetColumn,
    {
      field: 'scene',
      slots: { default: 'scene' },
      title: t('pages.ai.usage.scene'),
      width: 110,
    },
    { field: 'calls', title: t('pages.ai.usage.calls'), width: 100 },
    {
      field: 'failures',
      slots: { default: 'failures' },
      title: t('pages.ai.usage.failures'),
      width: 100,
    },
    {
      field: 'successRate',
      slots: { default: 'successRate' },
      title: t('pages.ai.usage.successRate'),
      width: 120,
    },
    {
      field: 'tokens',
      slots: { default: 'tokens' },
      title: t('pages.ai.usage.tokens'),
      width: 180,
    },
    {
      field: 'avgDurationMs',
      slots: { default: 'duration' },
      title: t('pages.ai.usage.avgDuration'),
      width: 130,
    },
    {
      field: 'action',
      slots: { default: 'action' },
      title: t('pages.common.action'),
      width: 90,
      align: 'center',
    },
  ];
}
