import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const columns: VxeGridProps['columns'] = [
  { type: 'seq', title: '序号', width: 50, align: 'center' },
  { title: '模块', field: 'moduleName', minWidth: 140 },
  { title: '种子版本', field: 'seedVersion', width: 120 },
  { title: '菜单', field: 'menuCount', width: 90 },
  { title: '字典类型', field: 'dictTypeCount', width: 110 },
  { title: '字典数据', field: 'dictDataCount', width: 110 },
  { title: '参数', field: 'configCount', width: 90 },
  { title: '最近同步', field: 'appliedAt', formatter: dateCell, minWidth: 180 },
];
