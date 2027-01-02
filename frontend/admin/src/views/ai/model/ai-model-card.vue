<script setup lang="ts">
import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { CardActionItem } from '@mud/ui/business/entity-card';
import type { SwitchProps } from 'antdv-next';

import { computed } from 'vue';

import { AiModelTypeLabel } from '@/components';
import { ApiSwitch } from '@/components/global';
import { LinkOutlined } from '@antdv-next/icons';
import { YesNo } from '@mud/foundation';
import {
  CardActions,
  EntityCard,
  EntityCardField,
} from '@mud/ui/business/entity-card';
import { useI18n } from '@mud/ui/locales';
import { Checkbox, Tag } from 'antdv-next';

import { findProviderMeta } from './provider-presets';

defineOptions({ name: 'AiModelCard' });

const props = defineProps<{
  actions: CardActionItem[];
  /** 是否被勾选（批量删除的选中态与表格共用） */
  checked: boolean;
  record: AiModel;
  /** 启用/停用回调：由页面负责确认弹窗与刷新 */
  statusApi: (checked: SwitchProps['checked']) => Promise<void>;
  /** 默认模型或只读时禁止切换状态 */
  statusDisabled: boolean;
}>();

const emit = defineEmits<{
  reload: [];
  select: [checked: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const modelType = computed<AiModelType>(() => props.record.modelType ?? 'Chat');
const preset = computed(() => findProviderMeta(props.record.provider));
/** 降级链展示：顺序即重试顺序，用箭头串起（卡片单行） */
const fallbackChainText = computed(() =>
  (props.record.fallbackChain ?? []).filter(Boolean).join(' → '),
);
/** 预设之外的自定义供应商用语义图标兜底（与表格、抽屉一致） */
const providerIcon = computed(() => preset.value?.icon ?? 'lucide:box');
const providerText = computed(() => {
  const key = (props.record.provider ?? '').trim();
  if (!key) {
    return '-';
  }
  return preset.value ? t(preset.value.labelKey) : key;
});
const title = computed(
  () =>
    props.record.displayName?.trim() ||
    props.record.modelName?.trim() ||
    props.record.modelKey,
);
const subtitle = computed(
  () => `${providerText.value} · ${props.record.modelKey}`,
);
/** 备注为空时整块不渲染，避免用上游模型名冒充描述造成重复信息 */
const remark = computed(() => props.record.remark?.trim() || '');
const isDefault = computed(() => props.record.isDefault === YesNo.Yes);
const hasApiKey = computed(() => Boolean(props.record.hasApiKey));
const apiKeyText = computed(() =>
  hasApiKey.value
    ? (props.record.apiKeyMasked ?? t('pages.ai.model.apiKeyConfigured'))
    : t('pages.ai.model.apiKeyMissing'),
);
const quotaText = computed(() => {
  const call = props.record.dailyCallLimit ?? 0;
  const token = props.record.dailyTokenLimit ?? 0;
  if (call <= 0 && token <= 0) {
    return t('pages.ai.model.unlimited');
  }
  return t('pages.ai.model.dailyLimitValue', { call, token });
});
/**
 * 类型参数：只拼已配置的项（全空则不渲染该行，避免出现「温度 - · TopP -」这类噪声），
 * Embedding 展示维度，Rerank 无参数。
 */
const paramsText = computed(() => {
  const record = props.record;
  if (modelType.value === 'Embedding') {
    return record.dimension
      ? t('pages.ai.model.dimensionValue', { count: record.dimension })
      : '';
  }
  if (modelType.value === 'Rerank') {
    return '';
  }
  const parts: string[] = [];
  if (record.temperature !== null && record.temperature !== undefined) {
    parts.push(`${t('pages.ai.model.temperatureLabel')} ${record.temperature}`);
  }
  if (record.topP !== null && record.topP !== undefined) {
    parts.push(`${t('pages.ai.model.topPLabel')} ${record.topP}`);
  }
  if (record.maxOutputTokens) {
    parts.push(
      `${t('pages.ai.model.maxOutputTokensLabel')} ${record.maxOutputTokens}`,
    );
  }
  if (record.reasoningEffort) {
    parts.push(
      `${t('pages.ai.model.reasoningEffortLabel')} ${record.reasoningEffort}`,
    );
  }
  return parts.join(' · ');
});

/** 第 4 行固定展示：优先模型参数，其次降级链，均无则占位，保证卡片 meta 恒为 4 行等高 */
const extraMetaText = computed(
  () => paramsText.value || fallbackChainText.value || '-',
);
</script>

<template>
  <EntityCard
    :data-model-type="modelType"
    :description="remark"
    class="ai-model-card"
    :icon="providerIcon"
    :selected="checked"
    :subtitle="subtitle"
    :title="title"
  >
    <template #corner>
      <ApiSwitch
        class="shrink-0"
        :api="statusApi"
        :checked-text="$t('pages.common.enable')"
        :disabled="statusDisabled"
        :value="record.status === '0'"
        :un-checked-text="$t('pages.common.disable')"
        @reload="emit('reload')"
      />
    </template>

    <template #tags>
      <Checkbox
        :checked="checked"
        @update:checked="(value) => emit('select', Boolean(value))"
      />
      <AiModelTypeLabel :type="modelType" tag size="small" />
      <Tag v-if="isDefault" color="green">
        {{ $t('pages.ai.model.defaultTag') }}
      </Tag>
    </template>

    <template #subtitle>
      {{ providerText }} · <span class="font-mono">{{ record.modelKey }}</span>
    </template>

    <template #meta>
      <EntityCardField
        :label="$t('pages.ai.model.cardEndpointLabel')"
        :text="record.baseUrl"
      >
        <span class="flex min-w-0 items-center gap-1">
          <LinkOutlined class="size-3.5 shrink-0 opacity-60" />
          <span class="truncate font-mono">{{ record.baseUrl || '-' }}</span>
        </span>
      </EntityCardField>

      <EntityCardField
        :label="$t('pages.ai.model.cardApiKeyLabel')"
        :text="apiKeyText"
      >
        <span :class="hasApiKey ? '' : 'text-warning'">{{ apiKeyText }}</span>
      </EntityCardField>

      <EntityCardField
        :label="$t('pages.ai.model.cardQuotaLabel')"
        :text="quotaText"
      >
        {{ quotaText }}
      </EntityCardField>

      <EntityCardField
        :label="$t('pages.ai.model.cardParamsLabel')"
        :text="extraMetaText"
        mono
      >
        {{ extraMetaText }}
      </EntityCardField>
    </template>

    <template #actions>
      <CardActions :items="actions" />
    </template>
  </EntityCard>
</template>
