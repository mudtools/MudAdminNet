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
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.workflow.spel.expression',
    field: 'viewSpel',
    align: 'left',
    headerAlign: 'center',
    minWidth: 240,
    slots: {
      default: ({ row }) => {
        const prefix = row.viewSpel.slice(0, row.viewSpel.indexOf('{') + 1);
        const componentName = row.viewSpel.slice(
          row.viewSpel.indexOf('{') + 1,
          row.viewSpel.indexOf('.'),
        );
        const methodName = row.viewSpel.slice(
          row.viewSpel.indexOf('.'),
          row.viewSpel.indexOf('('),
        );
        const methodParams = row.viewSpel.slice(
          row.viewSpel.indexOf('('),
          row.viewSpel.indexOf(')'),
        );
        const suffix = row.viewSpel.slice(
          row.viewSpel.indexOf(')'),
          row.viewSpel.indexOf('}') + 1,
        );
        return (
          <div class="overflow-hidden font-bold text-ellipsis whitespace-nowrap">
            {prefix}
            <span class="text-blue-700">{componentName}</span>
            <span class="text-purple-700">{methodName}</span>
            <span class="text-red-700">{methodParams}</span>
            {suffix}
          </div>
        );
      },
    },
  },
  {
    title: 'pages.workflow.spel.description',
    field: 'remark',
    align: 'left',
    headerAlign: 'center',
    minWidth: 200,
  },
  {
    title: 'pages.common.status',
    field: 'status',
    resizable: false,
    align: 'center',
    width: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.SYS_NORMAL_DISABLE);
      },
    },
  },
  {
    field: 'createTime',
    title: 'pages.common.createTime',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
