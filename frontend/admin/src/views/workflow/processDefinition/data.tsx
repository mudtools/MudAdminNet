import type { VxeGridProps } from 'vxe-table';

import { OptionsTag } from '@/components/table';
import { $t } from '@/locales';

import { formatDefinitionVersion, publishStatusOptions } from './constant';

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
      default: ({ row }) => {
        const cellValue = row.isPublish;
        return (
          <OptionsTag
            options={publishStatusOptions.map((item) => ({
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
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 'auto',
  },
];
