import type { DictData } from '@/api/system/dict/dict-data-model';
import type { VxeGridProps } from 'vxe-table';

import { renderDictTag } from '@/utils/render';
import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 40 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.dict.data.tag',
    field: 'cssClass',
    slots: {
      default: ({ row }) => {
        const { dictValue } = row as DictData;
        return renderDictTag(dictValue, [row]);
      },
    },
  },
  {
    title: 'pages.system.dict.data.value',
    field: 'dictValue',
  },
  {
    title: 'pages.system.dict.data.sort',
    field: 'dictSort',
  },
  {
    title: 'pages.system.dict.data.remark',
    field: 'remark',
  },
  {
    title: 'pages.common.createTime',
    field: 'createTime',
    width: '150',
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: '110',
  },
];
