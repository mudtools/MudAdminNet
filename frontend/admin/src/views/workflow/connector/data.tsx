import type { FlowConnector } from '@/api/workflow/connector/model';
import type { VxeGridProps } from 'vxe-table';

import { DictEnum } from '@/constants';
import { dateCell } from '@/utils';
import { renderDict, renderHttpMethodTag } from '@/utils/render';

/** HTTP 方法（与后端 AllowedMethods 对齐） */
export const methodOptions = ['GET', 'POST', 'PUT', 'PATCH'].map((value) => ({
  label: value,
  value,
}));

/** 凭据类型（OAuth2 客户端凭据暂未开放，不在此列出） */
export const credentialOptions = [
  { label: '无凭据', value: 'NONE' },
  { label: 'API Key（X-Api-Key）', value: 'API_KEY' },
  { label: 'Bearer Token', value: 'BEARER' },
  { label: 'Basic（user:password）', value: 'BASIC' },
  { label: 'HMAC-SHA256 签名', value: 'HMAC' },
];

/** 启用状态选项 */
export const enabledOptions = [
  { label: '启用', value: 1 },
  { label: '停用', value: 0 },
];

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    title: '编码',
    field: 'code',
    align: 'left',
    headerAlign: 'center',
    minWidth: 150,
  },
  {
    title: '名称',
    field: 'name',
    align: 'left',
    headerAlign: 'center',
    minWidth: 160,
  },
  {
    title: '方法',
    field: 'method',
    width: 100,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) => renderHttpMethodTag(row.method),
    },
  },
  {
    title: '基础地址',
    field: 'baseUrl',
    align: 'left',
    headerAlign: 'center',
    minWidth: 260,
    slots: {
      default: ({ row }) => <span class="break-all">{row.baseUrl}</span>,
    },
  },
  {
    title: '凭据',
    field: 'credentialType',
    width: 130,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) =>
        renderDict(row.credentialType, DictEnum.WF_CONNECTOR_CREDENTIAL),
    },
  },
  {
    title: '状态',
    field: 'enabled',
    width: 90,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) =>
        renderDict(String(row.enabled), DictEnum.SYS_NORMAL_DISABLE),
    },
  },
  {
    title: '超时/重试',
    field: 'timeoutMs',
    width: 120,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }: { row: FlowConnector }) =>
        `${row.timeoutMs}ms / ${row.retryCount}次`,
    },
  },
  {
    title: '创建时间',
    field: 'createTime',
    width: 180,
    align: 'center',
    resizable: false,
    formatter: dateCell,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
