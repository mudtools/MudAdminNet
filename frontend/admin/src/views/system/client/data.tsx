import type { VxeGridProps } from 'vxe-table';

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
        {accessPathList[0]} {accessPathList.length > 1 ? '等' : ''}
      </Tag>
    </Tooltip>
  );
}

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 60,
    align: 'center',
  },
  {
    title: '客户端ID',
    field: 'clientId',
    showOverflow: true,
  },
  {
    title: '客户端key',
    field: 'clientKey',
  },
  {
    title: '客户端密钥',
    field: 'clientSecret',
  },
  {
    title: '授权类型',
    field: 'grantTypeList',
    width: 90,
    slots: {
      default: ({ row }) => {
        if (!row.grantTypeList) {
          return '无';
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
    title: '设备类型',
    field: 'deviceType',
    width: 90,
    slots: {
      default: ({ row }) => {
        return renderDict(row.deviceType, DictEnum.SYS_DEVICE_TYPE);
      },
    },
  },
  {
    title: '所属域',
    field: 'domain',
    width: 100,
    slots: {
      default: ({ row }) => {
        return row.domain === 'biz' ? (
          <Tag color="blue">业务端</Tag>
        ) : (
          <Tag color="gold">管理端</Tag>
        );
      },
    },
  },
  {
    title: '最低版本',
    field: 'minClientVersion',
    width: 90,
    slots: {
      default: ({ row }) => row.minClientVersion || '-',
    },
  },
  {
    title: 'Token活跃时间',
    field: 'activeTimeout',
    width: 110,
    formatter({ row }) {
      return `${row.activeTimeout}秒`;
    },
  },
  {
    title: 'Token超时时间',
    field: 'timeout',
    width: 110,
    formatter({ row }) {
      return `${row.timeout}秒`;
    },
  },
  {
    title: '允许访问路径',
    field: 'accessPath',
    showOverflow: true,
    slots: {
      default: ({ row }) => {
        const accessPathList = (row.accessPathList as string[]) ?? [];
        return renderList(accessPathList, '全部路径');
      },
    },
  },
  {
    title: 'IP白名单',
    field: 'ipWhitelist',
    showOverflow: true,
    slots: {
      default: ({ row }) => {
        const ipWhitelist = (row.ipWhitelistList as string[]) ?? [];
        return renderList(ipWhitelist, '全部IP');
      },
    },
  },
  {
    title: '状态',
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
    title: '操作',
    resizable: false,
  },
];
