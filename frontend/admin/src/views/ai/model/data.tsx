import type { AiModelType } from '@/api/ai/model/model';
import type { VxeGridProps } from 'vxe-table';

import { $t } from '@/locales';
import { IconifyIcon } from '@mud/ui/icons';
import { Tag } from 'antdv-next';

import { AI_MODEL_TYPE_OPTIONS } from './model';
import { findProviderPreset } from './provider-presets';

const AI_MODEL_TYPE_META: Record<AiModelType, { color: string; icon: string }> =
  {
    Chat: { color: 'blue', icon: 'lucide:bot-message-square' },
    Embedding: { color: 'purple', icon: 'lucide:brain' },
    Rerank: { color: 'orange', icon: 'lucide:chart-column' },
  };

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
        const preset = findProviderPreset(provider);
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
      default: ({ row }) => {
        const type = (row.modelType ?? 'Chat') as AiModelType;
        const meta = AI_MODEL_TYPE_META[type] ?? AI_MODEL_TYPE_META.Chat;
        return (
          <Tag class="inline-flex items-center gap-1" color={meta.color}>
            <IconifyIcon class="size-3.5 shrink-0" icon={meta.icon} />
            <span>
              {$t(
                AI_MODEL_TYPE_OPTIONS.find((item) => item.value === type)
                  ?.label ?? 'pages.ai.model.typeChat',
              )}
            </span>
          </Tag>
        );
      },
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
    title: 'pages.ai.model.columnDailyQuota',
    field: 'dailyQuota',
    width: 90,
    slots: {
      default: ({ row }) =>
        row.dailyQuota && row.dailyQuota > 0 ? (
          $t('pages.ai.model.dailyQuotaValue', { count: row.dailyQuota })
        ) : (
          <Tag>{$t('pages.ai.model.unlimited')}</Tag>
        ),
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
