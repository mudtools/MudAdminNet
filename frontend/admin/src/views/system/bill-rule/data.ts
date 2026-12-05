import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    title: 'pages.system.billRule.ruleCode',
    field: 'ruleCode',
    minWidth: 160,
  },
  {
    title: 'pages.system.billRule.ruleName',
    field: 'ruleName',
    minWidth: 160,
  },
  {
    title: 'pages.system.billRule.category',
    field: 'category',
    width: 110,
    slots: {
      default: ({ row }) => {
        return row.category
          ? renderDict(row.category, DictEnum.BILL_RULE_CATEGORY)
          : '-';
      },
    },
  },
  {
    title: 'pages.system.billRule.example',
    field: 'example',
    minWidth: 220,
    showOverflow: true,
  },
  {
    title: 'pages.system.billRule.unique',
    field: 'uniqueFlag',
    width: 80,
    align: 'center',
    slots: {
      default: ({ row }) => {
        return renderDict(row.uniqueFlag, DictEnum.SYS_YES_NO);
      },
    },
  },
  {
    title: 'pages.common.status',
    field: 'status',
    width: 100,
    align: 'center',
    slots: { default: 'status' },
  },
  {
    title: 'pages.system.billRule.updateTime',
    field: 'updateTime',
    width: 160,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 'auto',
  },
];
