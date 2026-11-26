import type { VxeGridProps } from 'vxe-table';

import { OptionsTag } from '@/components/table';
import { dateCell } from '@mud/foundation';

/** 表单类型（与后端 wf_form_type 字典一致） */
export const formTypeOptions = [
  { label: '内置表单', value: 0, color: 'blue' },
  { label: '外挂表单', value: 1, color: 'default' },
];

/** 发布状态（与后端 wf_form_publish_status 字典一致） */
export const publishOptions = [
  { label: '未发布', value: 0, color: 'default' },
  { label: '已发布', value: 1, color: 'success' },
  { label: '已失效', value: 9, color: 'error' },
];

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: '序号',
    width: 50,
    align: 'center',
  },
  { field: 'formName', title: '表单名称', minWidth: 160 },
  { field: 'formCode', title: '表单编码', minWidth: 160 },
  {
    field: 'formType',
    title: '类型',
    width: 110,
    slots: {
      default: ({ row }) => (
        <OptionsTag options={formTypeOptions} value={row.formType} />
      ),
    },
  },
  { field: 'version', title: '版本', width: 90 },
  {
    field: 'referenceCount',
    title: '引用数',
    width: 90,
    align: 'center',
    formatter: ({ cellValue }) => cellValue ?? 0,
  },
  {
    field: 'isPublish',
    title: '状态',
    width: 100,
    slots: {
      default: ({ row }) => (
        <OptionsTag options={publishOptions} value={row.isPublish} />
      ),
    },
  },
  {
    field: 'updateTime',
    title: '更新时间',
    width: 180,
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
