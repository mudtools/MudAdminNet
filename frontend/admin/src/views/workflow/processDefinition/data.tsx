import type { VxeGridProps } from 'vxe-table';

import { renderDict } from '@/utils/render';
import { DictEnum } from '@mud/foundation';

import { formatDefinitionVersion } from './constant';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    field: 'flowName',
    title: 'pages.workflow.processDefinition.flowName',
    minWidth: 150,
  },
  {
    field: 'flowCode',
    title: 'pages.workflow.processDefinition.flowCode',
    minWidth: 150,
  },
  {
    field: 'version',
    title: 'pages.workflow.processDefinition.version',
    minWidth: 80,
    formatter: ({ cellValue }) => formatDefinitionVersion(cellValue),
  },
  {
    field: 'activityStatus',
    title: 'pages.workflow.processDefinition.activityStatus',
    minWidth: 100,
    slots: {
      default: 'activityStatus',
    },
  },
  {
    field: 'isPublish',
    title: 'pages.workflow.processDefinition.publishStatus',
    minWidth: 100,
    slots: {
      default: ({ row }) =>
        renderDict(row.isPublish, DictEnum.WF_FORM_PUBLISH_STATUS),
    },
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
