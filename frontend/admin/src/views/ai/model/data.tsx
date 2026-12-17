import type { AiModelType } from '@/api/ai/model/model';
import type { VxeGridProps } from 'vxe-table';

import { AiModelTypeLabel } from '@/components';
import { $t } from '@/locales';
import { IconifyIcon } from '@mud/ui/icons';
import { Tag } from 'antdv-next';

import { findProviderMeta } from './provider-presets';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: 'pages.common.serial',
    width: 50,
    align: 'center',
  },
  {
    title: 'pages.ai.model.columnModelKey',
    field: 'modelKey',
    width: 130,
  },
  {
    title: 'pages.ai.model.columnDisplayName',
    field: 'displayName',
    width: 180,
  },
  {
    title: 'pages.ai.model.columnProvider',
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
        const preset = findProviderMeta(provider);
        return (
          <div
            class="flex items-center gap-1.5"
            title={preset ? $t(preset.labelKey) : undefined}
          >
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
    title: 'pages.ai.model.columnModelName',
    field: 'modelName',
    width: 120,
  },
  {
    title: 'pages.ai.model.columnType',
    field: 'modelType',
    width: 150,
    slots: {
      default: ({ row }) => (
        <AiModelTypeLabel
          size="small"
          tag
          type={(row.modelType ?? 'Chat') as AiModelType}
        />
      ),
    },
  },
  {
    title: 'pages.ai.model.columnTypeParams',
    field: 'dimension',
    width: 190,
    slots: {
      default: ({ row }) => {
        const type = row.modelType ?? 'Chat';
        if (type === 'Embedding') {
          return row.dimension
            ? $t('pages.ai.model.dimensionValue', { count: row.dimension })
            : '-';
        }
        if (type === 'Rerank') {
          return '-';
        }
        return (
          <div class="flex flex-col gap-0.5">
            <span>
              {$t('pages.ai.model.chatParams', {
                temperature: row.temperature ?? '-',
                topP: row.topP ?? '-',
                maxOutputTokens: row.maxOutputTokens ?? '-',
              })}
            </span>
            {(row.reasoningEffort || row.reasoningOutput) && (
              <span class="text-muted-foreground text-xs">
                {$t('pages.ai.model.chatReasoningParams', {
                  effort: row.reasoningEffort ?? '-',
                  output: row.reasoningOutput ?? '-',
                })}
              </span>
            )}
          </div>
        );
      },
    },
  },
  {
    title: 'pages.ai.model.columnEndpoint',
    field: 'baseUrl',
    align: 'left',
    width: 200,
    minWidth: 120,
    showOverflow: true,
  },
  {
    title: 'pages.ai.model.columnTools',
    field: 'supportsTools',
    width: 80,
    slots: {
      default: ({ row }) =>
        (row.modelType ?? 'Chat') !== 'Chat' ? (
          '-'
        ) : row.supportsTools === 'Y' ? (
          <Tag color="blue">{$t('pages.ai.model.toolsSupported')}</Tag>
        ) : (
          <Tag>{$t('pages.ai.model.toolsUnsupported')}</Tag>
        ),
    },
  },
  {
    title: 'pages.ai.model.columnApiKey',
    field: 'apiKeyMasked',
    width: 160,
    slots: {
      default: ({ row }) =>
        row.hasApiKey ? (
          (row.apiKeyMasked ?? $t('pages.ai.model.apiKeyConfigured'))
        ) : (
          <Tag color="orange">{$t('pages.ai.model.apiKeyMissing')}</Tag>
        ),
    },
  },
  {
    title: 'pages.ai.model.columnFallback',
    field: 'fallbackChain',
    width: 190,
    showOverflow: true,
    slots: {
      default: ({ row }) => {
        const chain = (row.fallbackChain ?? []).filter(Boolean) as string[];
        if (chain.length === 0) {
          return '-';
        }
        return (
          <span class="flex flex-wrap gap-1">
            {chain.map((key, index) => (
              <Tag color="orange" key={key}>
                {index + 1}. {key}
              </Tag>
            ))}
          </span>
        );
      },
    },
  },
  {
    title: 'pages.ai.model.columnDailyLimit',
    field: 'dailyCallLimit',
    width: 150,
    slots: {
      default: ({ row }) => {
        const call = row.dailyCallLimit ?? 0;
        const token = row.dailyTokenLimit ?? 0;
        if (call <= 0 && token <= 0) {
          return <Tag>{$t('pages.ai.model.unlimited')}</Tag>;
        }
        return $t('pages.ai.model.dailyLimitValue', { call, token });
      },
    },
  },
  {
    title: 'pages.ai.model.columnDefault',
    field: 'isDefault',
    width: 70,
    slots: {
      default: ({ row }) =>
        row.isDefault === 'Y' ? (
          <Tag color="green">{$t('pages.ai.model.defaultTag')}</Tag>
        ) : (
          '-'
        ),
    },
  },
  {
    title: 'pages.common.status',
    field: 'status',
    width: 80,
    slots: { default: 'status' },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    resizable: false,
    width: 250,
  },
];
