import type { VxeGridProps } from 'vxe-table';

import { OptionsTag } from '@/components/table';
import { $t } from '@/locales';
import { dateCell } from '@mud/foundation';

/** 表单类型（与后端 wf_form_type 字典一致） */
export const formTypeOptions = [
  { label: 'pages.workflow.form.typeInternal', value: 0, color: 'blue' },
  { label: 'pages.workflow.form.typeExternal', value: 1, color: 'default' },
];

/** 发布状态（与后端 wf_form_publish_status 字典一致） */
export const publishOptions = [
  {
    label: 'pages.workflow.form.publishUnpublished',
    value: 0,
    color: 'default',
  },
  { label: 'pages.workflow.form.publishPublished', value: 1, color: 'success' },
  { label: 'pages.workflow.form.publishInvalid', value: 9, color: 'error' },
];

export const columns: VxeGridProps['columns'] = [
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  { field: 'formName', title: 'pages.workflow.form.name', minWidth: 160 },
  { field: 'formCode', title: 'pages.workflow.form.code', minWidth: 160 },
  {
    field: 'formType',
    title: 'pages.workflow.form.type',
    width: 110,
    slots: {
      default: ({ row }) => (
        <OptionsTag
          options={formTypeOptions.map((item) => ({
            ...item,
            label: $t(item.label),
          }))}
          value={row.formType}
        />
      ),
    },
  },
  { field: 'version', title: 'pages.workflow.form.version', width: 90 },
  {
    field: 'referenceCount',
    title: 'pages.workflow.form.referenceCount',
    width: 90,
    align: 'center',
    formatter: ({ cellValue }) => cellValue ?? 0,
  },
  {
    field: 'isPublish',
    title: 'pages.common.status',
    width: 100,
    slots: {
      default: ({ row }) => (
        <OptionsTag
          options={publishOptions.map((item) => ({
            ...item,
            label: $t(item.label),
          }))}
          value={row.isPublish}
        />
      ),
    },
  },
  {
    field: 'updateTime',
    title: 'pages.workflow.form.updateTime',
    width: 180,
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
