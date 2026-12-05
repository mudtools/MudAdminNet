import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { getDictOptions } from '@/utils/dict';
import { renderDict, renderDictTags } from '@/utils/render';
import { DictEnum } from '@mud/foundation';
import { Tag, Tooltip } from 'antdv-next';

function renderList(list: string[], allText: string) {
  const accessPathList = (list as string[]) ?? [];
  if (accessPathList.length === 0) {
    return <Tag color="success">{allText}</Tag>;
  }
  return (
    <Tooltip
      title={
        <div class="flex flex-col px-2">
          {accessPathList.map((i) => (
            <span key={i}>{i}</span>
          ))}
        </div>
      }
    >
      <Tag color="processing">
        {accessPathList[0]}{' '}
        {accessPathList.length > 1 ? $t('pages.system.client.etc') : ''}
      </Tag>
    </Tooltip>
  );
}

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 60,
    align: 'center',
  },
  {
    title: 'pages.system.client.clientId',
    field: 'clientId',
    showOverflow: true,
  },
  {
    title: 'pages.system.client.clientKey',
    field: 'clientKey',
  },
  {
    title: 'pages.system.client.clientSecret',
    field: 'clientSecret',
  },
  {
    title: 'pages.system.client.grantType',
    field: 'grantTypeList',
    width: 90,
    slots: {
      default: ({ row }) => {
        if (!row.grantTypeList) {
          return $t('pages.system.client.none');
        }
        return renderDictTags(
          row.grantTypeList,
          getDictOptions(DictEnum.SYS_GRANT_TYPE),
          true,
          4,
        );
      },
    },
  },
  {
    title: 'pages.system.client.deviceType',
    field: 'deviceType',
    width: 90,
    slots: {
      default: ({ row }) => {
        return renderDict(row.deviceType, DictEnum.SYS_DEVICE_TYPE);
      },
    },
  },
  {
    title: 'pages.system.client.domain',
    field: 'domain',
    width: 100,
    slots: {
      default: ({ row }) => {
        return row.domain === 'biz' ? (
          <Tag color="blue">{$t('pages.common.bizDomain')}</Tag>
        ) : (
          <Tag color="gold">{$t('pages.common.adminDomain')}</Tag>
        );
      },
    },
  },
  {
    title: 'pages.system.client.minClientVersion',
    field: 'minClientVersion',
    width: 90,
    slots: {
      default: ({ row }) => row.minClientVersion || '-',
    },
  },
  {
    title: 'pages.system.client.activeTimeout',
    field: 'activeTimeout',
    width: 110,
    formatter({ row }) {
      return $t('pages.system.client.seconds', { value: row.activeTimeout });
    },
  },
  {
    title: 'pages.system.client.timeout',
    field: 'timeout',
    width: 110,
    formatter({ row }) {
      return $t('pages.system.client.seconds', { value: row.timeout });
    },
  },
  {
    title: 'pages.system.client.accessPath',
    field: 'accessPath',
    showOverflow: true,
    slots: {
      default: ({ row }) => {
        const accessPathList = (row.accessPathList as string[]) ?? [];
        return renderList(accessPathList, $t('pages.system.client.allPaths'));
      },
    },
  },
  {
    title: 'pages.system.client.ipWhitelist',
    field: 'ipWhitelist',
    showOverflow: true,
    slots: {
      default: ({ row }) => {
        const ipWhitelist = (row.ipWhitelistList as string[]) ?? [];
        return renderList(ipWhitelist, $t('pages.system.client.allIps'));
      },
    },
  },
  {
    title: 'pages.common.status',
    field: 'status',
    width: 80,
    slots: {
      default: 'status',
    },
  },
  {
    field: 'action',
    fixed: 'right',
    width: 100,
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
  },
];
