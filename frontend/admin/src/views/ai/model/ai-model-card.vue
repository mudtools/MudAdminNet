<script setup lang="ts">
import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { EntityCardTone } from '@mud/ui/business/entity-card';
import type { SwitchProps } from 'antdv-next';

import { computed } from 'vue';

import { AiModelTypeLabel } from '@/components';
import { ApiSwitch } from '@/components/global';
import { LinkOutlined } from '@antdv-next/icons';
import { EntityCard, EntityCardField } from '@mud/ui/business/entity-card';
import { useI18n } from '@mud/ui/locales';
import { Checkbox, Popconfirm, Tag } from 'antdv-next';

import { findProviderMeta } from './provider-presets';

defineOptions({ name: 'AiModelCard' });

const props = defineProps<{
  /** 是否有编辑权限（编辑 / 设默认 / 测试） */
  canEdit: boolean;
  /** 是否有删除权限 */
  canRemove: boolean;
  /** 是否被勾选（批量删除的选中态与表格共用） */
  checked: boolean;
  record: AiModel;
  /** 启用/停用回调：由页面负责确认弹窗与刷新 */
  statusApi: (checked: SwitchProps['checked']) => Promise<void>;
  /** 默认模型或只读时禁止切换状态 */
  statusDisabled: boolean;
}>();

const emit = defineEmits<{
  edit: [record: AiModel];
  reload: [];
  remove: [record: AiModel];
  select: [checked: boolean];
  setDefault: [record: AiModel];
  test: [record: AiModel];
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
const isDefault = computed(() => props.record.isDefault === 'Y');
/** 按模型类型着色的卡片光晕 */
const tone = computed<EntityCardTone>(() => {
  switch (modelType.value) {
    case 'Embedding': {
      return 'purple';
    }
    case 'Rerank': {
      return 'amber';
    }
    default: {
      return 'blue';
    }
  }
});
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
</script>

<template>
  <EntityCard
    :description="remark"
    :icon="providerIcon"
    :selected="checked"
    :subtitle="subtitle"
    :title="title"
    :tone="tone"
  >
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
        v-if="paramsText"
        :label="$t('pages.ai.model.cardParamsLabel')"
        :text="paramsText"
      >
        {{ paramsText }}
      </EntityCardField>

      <EntityCardField
        v-if="record.fallbackChain?.length"
        :label="$t('pages.ai.model.cardFallbackLabel')"
        :text="fallbackChainText"
        mono
      >
        {{ fallbackChainText }}
      </EntityCardField>
    </template>

    <template #actions>
      <action-button
        v-access:code="['ai:model:edit']"
        @click="emit('edit', record)"
      >
        {{ $t('pages.common.edit') }}
      </action-button>
      <action-button
        v-access:code="['ai:model:edit']"
        :disabled="isDefault"
        @click="emit('setDefault', record)"
      >
        {{ $t('pages.ai.model.setDefault') }}
      </action-button>
      <action-button
        v-access:code="['ai:model:edit']"
        @click="emit('test', record)"
      >
        {{ $t('pages.ai.model.test') }}
      </action-button>
      <span class="ml-auto shrink-0">
        <Popconfirm
          placement="top"
          :title="$t('pages.common.deleteConfirm')"
          @confirm="emit('remove', record)"
        >
          <action-button
            v-access:code="['ai:model:remove']"
            danger
            :disabled="isDefault"
            @click.stop=""
          >
            {{ $t('pages.common.delete') }}
          </action-button>
        </Popconfirm>
      </span>
    </template>
  </EntityCard>
</template>
