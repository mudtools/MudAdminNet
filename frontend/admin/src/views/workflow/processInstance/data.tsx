import type { VxeGridProps } from 'vxe-table';

import { OptionsTag } from '@/components/table';
import { $t } from '@/locales';
import { renderDict } from '@/utils/render';
import { DictEnum } from '@mud/foundation';

import { activityStatusOptions } from '../processDefinition/constant';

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
    title: 'pages.workflow.processInstance.flowName',
    minWidth: 150,
  },
  {
    field: 'nodeName',
    title: 'pages.workflow.processInstance.taskName',
    minWidth: 150,
  },
  {
    field: 'flowCode',
    title: 'pages.workflow.processInstance.flowCode',
    minWidth: 150,
  },
  {
    field: 'formName',
    title: 'pages.workflow.processInstance.form',
    minWidth: 150,
  },
  {
    field: 'createByName',
    title: 'pages.workflow.processInstance.applicant',
    minWidth: 150,
  },
  {
    field: 'version',
    title: 'pages.workflow.processInstance.version',
    minWidth: 150,
    formatter: ({ cellValue }) => `V${cellValue}.0`,
  },
  {
    field: 'activityStatus',
    title: 'pages.common.status',
    minWidth: 100,
    slots: {
      default: ({ row }) => {
        const cellValue = row.activityStatus;
        return (
          <OptionsTag
            options={activityStatusOptions.map((item) => ({
              ...item,
              label: $t(item.label),
            }))}
            value={cellValue}
          />
        );
      },
    },
  },
  {
    field: 'flowStatus',
    title: 'pages.workflow.processInstance.flowStatus',
    minWidth: 100,
    slots: {
      default: ({ row }) => {
        return renderDict(row.flowStatus, DictEnum.WF_BUSINESS_STATUS);
      },
    },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 200,
  },
];
