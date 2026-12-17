import type { VxeGridProps } from 'vxe-table';

import { getDictOptions } from '@/utils/dict';
import { renderDict } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

/** 表单类型（取自 wf_form_type 字典，值为数字） */
export const formTypeOptions = getDictOptions(DictEnum.WF_FORM_TYPE, true);

/** 发布状态（取自 wf_form_publish_status 字典，值为数字） */
export const publishOptions = getDictOptions(
  DictEnum.WF_FORM_PUBLISH_STATUS,
  true,
);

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
      default: ({ row }) => renderDict(row.formType, DictEnum.WF_FORM_TYPE),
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
      default: ({ row }) =>
        renderDict(row.isPublish, DictEnum.WF_FORM_PUBLISH_STATUS),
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
