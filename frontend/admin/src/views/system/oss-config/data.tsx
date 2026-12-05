import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { Tag } from 'antdv-next';

const accessPolicyOptions = [
  {
    color: 'orange',
    label: 'pages.system.ossConfig.accessPolicyPrivate',
    value: '0',
  },
  {
    color: 'green',
    label: 'pages.system.ossConfig.accessPolicyPublic',
    value: '1',
  },
  {
    color: 'blue',
    label: 'pages.system.ossConfig.accessPolicyCustom',
    value: '2',
  },
];

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.system.ossConfig.configKey',
    field: 'configKey',
  },
  {
    title: 'pages.system.ossConfig.endpoint',
    field: 'endpoint',
    showOverflow: true,
  },
  {
    title: 'pages.system.ossConfig.bucketName',
    field: 'bucketName',
  },
  {
    title: 'pages.system.ossConfig.region',
    field: 'region',
  },
  {
    title: 'pages.system.ossConfig.accessPolicy',
    field: 'accessPolicy',
    slots: {
      default: ({ row }) => {
        const current = accessPolicyOptions.find(
          (item) => item.value === row.accessPolicy,
        );
        if (current) {
          return <Tag color={current.color}>{$t(current.label)}</Tag>;
        }
        return $t('pages.system.ossConfig.unknownType');
      },
    },
  },
  {
    title: 'pages.system.ossConfig.isDefault',
    field: 'status',
    slots: {
      default: 'status',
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
