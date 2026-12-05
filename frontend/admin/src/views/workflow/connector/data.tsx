import type { FlowConnector } from '@/api/workflow/connector/model';
import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { renderDict, renderHttpMethodTag } from '@/utils/render';
import { dateCell, DictEnum } from '@mud/foundation';

/** HTTP 方法（与后端 AllowedMethods 对齐） */
export const methodOptions = ['GET', 'POST', 'PUT', 'PATCH'].map((value) => ({
  label: value,
  value,
}));

/** 凭据类型（OAuth2 客户端凭据暂未开放，不在此列出） */
export const credentialOptions = [
  { label: 'pages.workflow.connector.credentialOptions.none', value: 'NONE' },
  {
    label: 'pages.workflow.connector.credentialOptions.apiKey',
    value: 'API_KEY',
  },
  {
    label: 'pages.workflow.connector.credentialOptions.bearer',
    value: 'BEARER',
  },
  {
    label: 'pages.workflow.connector.credentialOptions.basic',
    value: 'BASIC',
  },
  { label: 'pages.workflow.connector.credentialOptions.hmac', value: 'HMAC' },
];

/** 启用状态选项 */
export const enabledOptions = [
  { label: 'pages.common.enable', value: 1 },
  { label: 'pages.common.disable', value: 0 },
];

export const columns: VxeGridProps['columns'] = [
  {
    type: 'checkbox',
    width: 45,
    align: 'center',
    resizable: false,
  },
  {
    title: 'pages.workflow.connector.code',
    field: 'code',
    align: 'left',
    headerAlign: 'center',
    minWidth: 150,
  },
  {
    title: 'pages.workflow.connector.name',
    field: 'name',
    align: 'left',
    headerAlign: 'center',
    minWidth: 160,
  },
  {
    title: 'pages.workflow.connector.method',
    field: 'method',
    width: 100,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }) => renderHttpMethodTag(row.method),
    },
  },
  {
    title: 'pages.workflow.connector.baseUrl',
    field: 'baseUrl',
    align: 'left',
    headerAlign: 'center',
    minWidth: 260,
    slots: {
      default: ({ row }) => <span class="break-all">{row.baseUrl}</span>,
    },
  },
  {
    title: 'pages.workflow.connector.credential',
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
    title: 'pages.common.status',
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
    title: 'pages.workflow.connector.timeoutRetry',
    field: 'timeoutMs',
    width: 120,
    align: 'center',
    resizable: false,
    slots: {
      default: ({ row }: { row: FlowConnector }) =>
        $t('pages.workflow.connector.timeoutRetryValue', {
          timeout: row.timeoutMs,
          retry: row.retryCount,
        }),
    },
  },
  {
    title: 'pages.common.createTime',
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
    title: 'pages.common.action',
    resizable: false,
    align: 'center',
    width: 'auto',
  },
];
