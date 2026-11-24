import type { VxeGridProps } from 'vxe-table';

import { Tag } from 'antdv-next';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 60,
    align: 'center',
  },
  {
    title: '模型标识',
    field: 'modelKey',
    width: 180,
  },
  {
    title: '展示名',
    field: 'displayName',
    width: 180,
  },
  {
    title: '供应商',
    field: 'provider',
    width: 120,
  },
  {
    title: '上游模型名',
    field: 'modelName',
    width: 180,
  },
  {
    title: '端点',
    field: 'baseUrl',
    minWidth: 240,
    showOverflow: true,
  },
  {
    title: '工具调用',
    field: 'supportsTools',
    width: 110,
    slots: {
      default: ({ row }) =>
        row.supportsTools === 'Y' ? (
          <Tag color="blue">支持</Tag>
        ) : (
          <Tag>不支持</Tag>
        ),
    },
  },
  {
    title: '密钥',
    field: 'apiKeyMasked',
    width: 160,
    slots: {
      default: ({ row }) =>
        row.hasApiKey ? (
          (row.apiKeyMasked ?? '已配置')
        ) : (
          <Tag color="orange">未配置</Tag>
        ),
    },
  },
  {
    title: '降级模型',
    field: 'fallbackModelKey',
    width: 150,
    showOverflow: true,
    slots: {
      default: ({ row }) =>
        row.fallbackModelKey ? (
          <Tag color="orange">{row.fallbackModelKey}</Tag>
        ) : (
          '-'
        ),
    },
  },
  {
    title: '每日配额',
    field: 'dailyQuota',
    width: 110,
    slots: {
      default: ({ row }) =>
        row.dailyQuota && row.dailyQuota > 0 ? (
          `${row.dailyQuota} 次/人/天`
        ) : (
          <Tag>不限</Tag>
        ),
    },
  },
  {
    title: '默认',
    field: 'isDefault',
    width: 90,
    slots: {
      default: ({ row }) =>
        row.isDefault === 'Y' ? <Tag color="green">默认</Tag> : '-',
    },
  },
  {
    title: '状态',
    field: 'status',
    width: 110,
    slots: { default: 'status' },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 220,
  },
];
