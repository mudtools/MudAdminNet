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
/** 有备注优先展示备注，否则退回上游模型名，保证卡片高度一致 */
const description = computed(
  () => props.record.remark?.trim() || props.record.modelName || '-',
);
const isDefault = computed(() => props.record.isDefault === 'Y');
const isDisabled = computed(() => props.record.status === '1');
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
const apiKeyText = computed(() =>
  props.record.hasApiKey
    ? (props.record.apiKeyMasked ?? t('pages.ai.model.apiKeyConfigured'))
    : t('pages.ai.model.apiKeyMissing'),
);
const quotaText = computed(() =>
  props.record.dailyQuota && props.record.dailyQuota > 0
    ? t('pages.ai.model.dailyQuotaValue', { count: props.record.dailyQuota })
    : t('pages.ai.model.unlimited'),
);
/** 类型参数：Embedding 看维度，Rerank 无参数，Chat 看采样与推理档位 */
const paramsText = computed(() => {
  if (modelType.value === 'Embedding') {
    return props.record.dimension
      ? t('pages.ai.model.dimensionValue', { count: props.record.dimension })
      : '';
  }
  if (modelType.value === 'Rerank') {
    return '';
  }
  return t('pages.ai.model.chatParams', {
    maxOutputTokens: props.record.maxOutputTokens ?? '-',
    temperature: props.record.temperature ?? '-',
    topP: props.record.topP ?? '-',
  });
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
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-12 -right-12 size-32 rounded-full transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
      :class="surface"
    ></span>
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-5 -right-5 size-16 rounded-full transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
      :class="surface"
    ></span>
    <div class="relative z-10 flex h-full flex-col gap-3">
      <div class="flex items-start gap-2">
        <Checkbox
          :checked="checked"
          @update:checked="(value) => emit('select', Boolean(value))"
        />
        <div class="flex min-w-0 flex-1 flex-wrap items-center gap-1.5">
          <AiModelTypeLabel :type="modelType" tag size="small" />
          <Tag v-if="isDefault" color="green">
            {{ $t('pages.ai.model.defaultTag') }}
          </Tag>
          <Tag v-if="isDisabled">{{ $t('pages.common.disable') }}</Tag>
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

      <div class="flex items-center gap-2.5">
        <span
          class="bg-muted flex size-10 shrink-0 items-center justify-center rounded-xl"
        >
          <IconifyIcon class="size-5" :icon="providerIcon" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="truncate font-medium" :title="title">{{ title }}</div>
          <div
            class="text-muted-foreground mt-0.5 truncate text-xs"
            :title="`${providerText} · ${record.modelKey}`"
          >
            {{ providerText }} ·
            <span class="font-mono">{{ record.modelKey }}</span>
          </div>
        </div>
      </div>

      <div
        class="text-muted-foreground line-clamp-2 min-h-10 text-xs leading-5"
        :title="description"
      >
        {{ description }}
      </div>

      <div
        class="text-muted-foreground flex flex-wrap items-center gap-x-3 gap-y-1 text-xs"
      >
        <span
          class="inline-flex min-w-0 items-center gap-1"
          :title="record.baseUrl"
        >
          <LinkOutlined class="size-3.5 shrink-0" />
          <span class="max-w-[200px] truncate font-mono">
            {{ record.baseUrl || '-' }}
          </span>
        </span>
        <span :class="record.hasApiKey ? '' : 'text-warning'">
          {{ $t('pages.ai.model.columnApiKey') }}：{{ apiKeyText }}
        </span>
        <span>
          {{ $t('pages.ai.model.columnDailyQuota') }}：{{ quotaText }}
        </span>
        <span v-if="record.fallbackModelKey">
          {{ $t('pages.ai.model.columnFallback') }}：{{
            record.fallbackModelKey
          }}
        </span>
      </div>

      <div v-if="paramsText" class="text-muted-foreground text-xs">
        {{ paramsText }}
      </div>

      <div class="mt-auto flex flex-wrap items-center gap-1 border-t pt-2">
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
      </div>
    </div>
  </Card>
</template>
