import type { VxeGridProps } from 'vxe-table';

import { DictEnum } from '@/constants';
import { dateCell } from '@/utils';
import { renderDict } from '@/utils/render';

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    type: 'seq',
    title: '序号',
    width: 60,
    align: 'center',
  },
  {
    title: '规则编码',
    field: 'ruleCode',
    minWidth: 160,
  },
  {
    title: '规则名称',
    field: 'ruleName',
    minWidth: 160,
  },
  {
    title: '分类',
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
    title: '示例值',
    field: 'example',
    minWidth: 220,
    showOverflow: true,
  },
  {
    title: '唯一',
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
    title: '状态',
    field: 'status',
    width: 100,
    align: 'center',
    slots: { default: 'status' },
  },
  {
    title: '更新时间',
    field: 'updateTime',
    width: 160,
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
