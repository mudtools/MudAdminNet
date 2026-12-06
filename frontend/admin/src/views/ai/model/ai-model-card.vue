<script setup lang="ts">
import type { AiModel, AiModelType } from '@/api/ai/model/model';
import type { SwitchProps } from 'antdv-next';

import { computed } from 'vue';

import { AiModelTypeLabel } from '@/components';
import { ApiSwitch } from '@/components/global';
import { LinkOutlined } from '@antdv-next/icons';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { Card, Checkbox, Popconfirm, Tag } from 'antdv-next';

import { findProviderPreset } from './provider-presets';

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
const preset = computed(() => findProviderPreset(props.record.provider));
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
/** 备注为空时整块不渲染，避免用上游模型名冒充描述造成重复信息 */
const remark = computed(() => props.record.remark?.trim() || '');
const isDefault = computed(() => props.record.isDefault === 'Y');
/** 按模型类型着色的角落光晕（纯装饰） */
const surface = computed(() => {
  switch (modelType.value) {
    case 'Embedding': {
      return 'bg-purple-500/10';
    }
    case 'Rerank': {
      return 'bg-orange-500/10';
    }
    default: {
      return 'bg-blue-500/10';
    }
  }
});
const hasApiKey = computed(() => Boolean(props.record.hasApiKey));
const apiKeyText = computed(() =>
  hasApiKey.value
    ? (props.record.apiKeyMasked ?? t('pages.ai.model.apiKeyConfigured'))
    : t('pages.ai.model.apiKeyMissing'),
);
const quotaText = computed(() =>
  props.record.dailyQuota && props.record.dailyQuota > 0
    ? t('pages.ai.model.dailyQuotaValue', { count: props.record.dailyQuota })
    : t('pages.ai.model.unlimited'),
);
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
  <Card
    class="group relative overflow-hidden transition-colors"
    size="small"
    :class="checked ? 'border-primary' : ''"
    :styles="{
      body: { display: 'flex', flexDirection: 'column', height: '100%' },
    }"
  >
    <!-- 按模型类型着色的角落光晕：两层同心圆，悬停时放大（纯装饰，不参与交互与读屏） -->
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-14 -right-14 size-36 rounded-full transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
      :class="surface"
    ></span>
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-6 -right-6 size-20 rounded-full transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
      :class="surface"
    ></span>

    <div class="relative z-10 flex h-full flex-col gap-2.5">
      <!-- 标签行：勾选 + 类型/默认标记，启停开关靠右 -->
      <div class="flex items-center gap-2">
        <Checkbox
          :checked="checked"
          @update:checked="(value) => emit('select', Boolean(value))"
        />
        <div class="flex min-w-0 flex-1 flex-wrap items-center gap-1.5">
          <AiModelTypeLabel :type="modelType" tag size="small" />
          <Tag v-if="isDefault" color="green">
            {{ $t('pages.ai.model.defaultTag') }}
          </Tag>
        </div>
        <ApiSwitch
          class="shrink-0"
          :api="statusApi"
          :checked-text="$t('pages.common.enable')"
          :disabled="statusDisabled"
          :value="record.status === '0'"
          :un-checked-text="$t('pages.common.disable')"
          @reload="emit('reload')"
        />
      </div>

      <!-- 身份区：供应商图标 + 展示名 + 供应商/标识 -->
      <div class="flex items-center gap-2.5">
        <span
          class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
        >
          <IconifyIcon class="size-5" :icon="providerIcon" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="truncate text-sm font-medium" :title="title">
            {{ title }}
          </div>
          <div
            class="text-muted-foreground mt-0.5 truncate text-xs"
            :title="`${providerText} · ${record.modelKey}`"
          >
            {{ providerText }} ·
            <span class="font-mono">{{ record.modelKey }}</span>
          </div>
        </div>
      </div>

      <p
        v-if="remark"
        class="text-muted-foreground line-clamp-2 text-xs leading-5"
        :title="remark"
      >
        {{ remark }}
      </p>

      <!-- 信息表：标签列定宽、值列截断，行高一致 -->
      <div
        class="grid grid-cols-[64px_minmax(0,1fr)] items-center gap-x-3 gap-y-1.5 border-t pt-2.5 text-xs"
      >
        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.model.cardEndpointLabel') }}
        </span>
        <span class="flex min-w-0 items-center gap-1" :title="record.baseUrl">
          <LinkOutlined class="size-3.5 shrink-0 opacity-60" />
          <span class="truncate font-mono">{{ record.baseUrl || '-' }}</span>
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.model.cardApiKeyLabel') }}
        </span>
        <span
          class="truncate"
          :class="hasApiKey ? '' : 'text-warning'"
          :title="apiKeyText"
        >
          {{ apiKeyText }}
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.model.cardQuotaLabel') }}
        </span>
        <span class="truncate">{{ quotaText }}</span>

        <template v-if="paramsText">
          <span class="text-muted-foreground shrink-0">
            {{ $t('pages.ai.model.cardParamsLabel') }}
          </span>
          <span class="truncate" :title="paramsText">{{ paramsText }}</span>
        </template>

        <template v-if="record.fallbackModelKey">
          <span class="text-muted-foreground shrink-0">
            {{ $t('pages.ai.model.cardFallbackLabel') }}
          </span>
          <span class="truncate font-mono" :title="record.fallbackModelKey">
            {{ record.fallbackModelKey }}
          </span>
        </template>
      </div>

      <!-- 操作区固定在卡片底部 -->
      <div class="mt-auto flex items-center gap-0.5 border-t pt-1.5">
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
      </div>
    </div>
  </Card>
</template>
