import type { VxeGridProps } from 'vxe-table';

import { IconifyIcon } from '@mud/ui/icons';
import { Tag } from 'antdv-next';

import { AI_MODEL_TYPE_OPTIONS } from './model';
import { findProviderPreset } from './provider-presets';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 50,
    align: 'center',
  },
  {
    title: '模型标识',
    field: 'modelKey',
    width: 130,
  },
  {
    title: '展示名',
    field: 'displayName',
    width: 180,
  },
  {
    title: '供应商',
    field: 'provider',
    align: 'center',
    width: 120,
    slots: {
      default: ({ row }) => {
        const provider = (row.provider as string | undefined)?.trim();
        if (!provider) {
          return '-';
        }
        // 预设之外的自定义供应商用语义图标兜底（与抽屉里的回退一致）
        const preset = findProviderPreset(provider);
        return (
          <div class="flex items-center gap-1.5" title={preset?.label}>
            <IconifyIcon
              class="size-4 shrink-0"
              icon={preset?.icon ?? 'lucide:box'}
            />
            <span>{provider}</span>
          </div>
        );
      },
    },
  },
  {
    title: '上游模型名',
    field: 'modelName',
    width: 120,
  },
  {
    title: '类型',
    field: 'modelType',
    width: 130,
    slots: {
      default: ({ row }) =>
        AI_MODEL_TYPE_OPTIONS.find(
          (item) => item.value === (row.modelType ?? 'Chat'),
        )?.label ?? 'Chat（对话）',
    },
  },
  {
    title: '类型参数',
    field: 'dimension',
    width: 190,
    slots: {
      default: ({ row }) => {
        const type = row.modelType ?? 'Chat';
        if (type === 'Embedding') {
          return row.dimension ? `${row.dimension} 维` : '-';
        }
        if (type === 'Rerank') {
          return '-';
        }
        return `温度 ${row.temperature ?? '-'} · TopP ${row.topP ?? '-'} · 最大 ${row.maxOutputTokens ?? '-'}`;
      },
    },
  },
  {
    title: '端点',
    field: 'baseUrl',
    align: 'left',
    width: 200,
    minWidth: 120,
    showOverflow: true,
  },
  {
    title: '工具调用',
    field: 'supportsTools',
    width: 80,
    slots: {
      default: ({ row }) =>
        (row.modelType ?? 'Chat') !== 'Chat' ? (
          '-'
        ) : row.supportsTools === 'Y' ? (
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
    width: 90,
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
    width: 70,
    slots: {
      default: ({ row }) =>
        row.isDefault === 'Y' ? <Tag color="green">默认</Tag> : '-',
    },
  },
  {
    title: '状态',
    field: 'status',
    width: 80,
    slots: { default: 'status' },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 250,
  },
];
