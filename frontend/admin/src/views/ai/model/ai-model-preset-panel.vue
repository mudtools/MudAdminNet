<script setup lang="ts">
import type { AiModelType } from '@/api/ai/model/model';

import type { ProviderModelPreset, ProviderPreset } from './provider-presets';

import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';

import { AiModelTypeIcon, AiModelTypeLabel } from '@/components';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { Divider, Segmented, Select, Tag } from 'antdv-next';

import { AI_MODEL_TYPE_OPTIONS } from './model';
import {
  PRESET_PANEL_WIDTH,
  resolvePresetPanelPlacement,
} from './preset-panel-placement';
import {
  findProviderMeta,
  hasPresetForType,
  presetModelsOfType,
  rerankEndpoint,
} from './provider-presets';

/**
 * 模板助手（非模态浮层面板）：浮在抽屉左侧，不带遮罩，表单与面板可同时操作。
 * 面板内浏览用途只影响筛选与预览，套用按钮才写入表单（避免"只浏览也改配置"）。
 */
const props = withDefaults(
  defineProps<{
    /** 表单已有端点/模型名：用于提示"套用会覆盖" */
    hasExisting: boolean;
    /** 目录加载失败：提示重试（拉取由抽屉负责） */
    loadFailed?: boolean;
    /** 目录加载中：禁用套用并显示加载态 */
    loading?: boolean;
    /** 当前表单的模型类型：面板用途跟随它，切换后自动重选可用模板 */
    modelType: AiModelType;
    /** 是否展示面板（由抽屉控制） */
    open: boolean;
    /** 后端模板目录聚合结果（唯一真源 GET /ai/model/presets） */
    presets: ProviderPreset[];
  }>(),
  { loading: false, loadFailed: false },
);

const emit = defineEmits<{
  apply: [payload: { model: ProviderModelPreset; preset: ProviderPreset }];
  /** 目录加载失败时请求抽屉重拉 */
  retry: [];
  'update:open': [value: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

/** antd 抽屉的内容包装节点：面板据此测位，避免把抽屉宽度写死 */
function findDrawerWrapper(): HTMLElement | undefined {
  const wrappers = document.querySelectorAll<HTMLElement>(
    '.ant-drawer.vben-drawer .ant-drawer-content-wrapper',
  );
  return wrappers.length > 0 ? wrappers[wrappers.length - 1] : undefined;
}

// 初值取浮层兜底位，量到抽屉位置后由 measurePanel 覆盖
const panelStyle = ref<Record<string, string>>({
  right: '12px',
  width: `${PRESET_PANEL_WIDTH}px`,
});
let drawerObserver: ResizeObserver | undefined;

function measurePanel() {
  const wrapper = findDrawerWrapper();
  if (!wrapper) {
    return;
  }
  const rect = wrapper.getBoundingClientRect();
  const { right, width } = resolvePresetPanelPlacement(
    window.innerWidth,
    rect.left,
  );
  panelStyle.value = { right, width };
}

/** 面板内浏览用途：只影响面板筛选与预览，套用后才写入表单 */
const purpose = ref<AiModelType>(props.modelType);
const presetKey = ref<string>();
const presetModelName = ref<string>();
/** 本次打开后是否已套用（只做视觉反馈，不关闭面板） */
const applied = ref(false);

/** 用途分段只放短标签，完整名称在预览里展示，避免 400 宽面板被截断 */
const purposeShortKeys: Record<AiModelType, string> = {
  Chat: 'pages.ai.model.presetPurposeChat',
  Embedding: 'pages.ai.model.presetPurposeEmbedding',
  Rerank: 'pages.ai.model.presetPurposeRerank',
};

const purposeOptions = computed(() =>
  AI_MODEL_TYPE_OPTIONS.map((item) => ({
    label: t(purposeShortKeys[item.value]),
    value: item.value,
  })),
);

/** 只列当前用途有模板的供应商：没有模板的厂商直接在表单里手填即可 */
const providerOptions = computed(() =>
  props.presets
    .filter((preset) => hasPresetForType(preset, purpose.value))
    .map((preset) => ({
      label: t(preset.labelKey),
      value: preset.key,
    })),
);

const activePreset = computed(() =>
  props.presets.find((preset) => preset.key === presetKey.value),
);

/** 下拉展示用：主标签是上游模型名（短且精确），副标签是友好名与维度 */
const modelOptions = computed(() =>
  presetModelsOfType(activePreset.value, purpose.value).map((model) => ({
    label: model.name,
    value: model.name,
  })),
);

const selectedModel = computed(() =>
  presetModelsOfType(activePreset.value, purpose.value).find(
    (model) => model.name === presetModelName.value,
  ),
);

/** 下拉项副文案：按上游模型名反查友好名与维度（避免给 Select option 加非标准字段） */
function modelMetaOf(name: unknown) {
  return presetModelsOfType(activePreset.value, purpose.value).find(
    (model) => model.name === name,
  );
}

function modelFriendly(name: unknown) {
  return String(name ?? '');
}

function modelDimension(name: unknown) {
  return modelMetaOf(name)?.dimension;
}

/** 下拉项图标：未知供应商用语义图标兜底 */
function presetIcon(key?: unknown) {
  return typeof key === 'string'
    ? (findProviderMeta(key)?.icon ?? 'lucide:box')
    : 'lucide:box';
}

/** Rerank 最终请求地址：与后端 BuildEndpoint 同口径 */
const activeRerankUrl = computed(() =>
  purpose.value === 'Rerank' ? rerankEndpoint(activePreset.value?.baseUrl) : '',
);

/** 选中供应商不支持新用途时，自动落到该用途的第一个可用模板 */
function syncSelection() {
  const preset = props.presets.find((item) => item.key === presetKey.value);
  const models = presetModelsOfType(preset, purpose.value);
  if (models.length > 0) {
    if (!models.some((model) => model.name === presetModelName.value)) {
      presetModelName.value = models[0]?.name;
    }
    return;
  }

  const fallback = props.presets.find((item) =>
    hasPresetForType(item, purpose.value),
  );
  presetKey.value = fallback?.key;
  presetModelName.value = presetModelsOfType(fallback, purpose.value)[0]?.name;
}

watch(
  () => props.modelType,
  (modelType) => {
    purpose.value = modelType;
  },
  { immediate: true },
);

watch(purpose, () => {
  syncSelection();
  applied.value = false;
});

watch(presetKey, (key) => {
  const preset = props.presets.find((item) => item.key === key);
  const models = presetModelsOfType(preset, purpose.value);
  if (!models.some((model) => model.name === presetModelName.value)) {
    presetModelName.value = models[0]?.name;
  }
  applied.value = false;
});

watch(presetModelName, () => {
  applied.value = false;
});

// 每次打开都从当前表单用途重新开始，避免沿用上次浏览状态造成误套用
watch(
  () => props.open,
  (open) => {
    if (!open) {
      drawerObserver?.disconnect();
      drawerObserver = undefined;
      window.removeEventListener('resize', measurePanel);
      return;
    }
    purpose.value = props.modelType;
    syncSelection();
    applied.value = false;
    // 抽屉此时已挂载，量一次位置并跟随其尺寸变化
    void nextTick(() => {
      measurePanel();
      const wrapper = findDrawerWrapper();
      if (wrapper && 'ResizeObserver' in window) {
        drawerObserver = new ResizeObserver(() => measurePanel());
        drawerObserver.observe(wrapper);
      }
      window.addEventListener('resize', measurePanel);
    });
  },
);

// 目录可能晚于面板到达（首次打开抽屉时目录还在请求中），到达后补一次选中回填
watch(
  () => props.presets,
  (presets) => {
    if (presets.length > 0 && !presetKey.value) {
      syncSelection();
    }
  },
);

onBeforeUnmount(() => {
  drawerObserver?.disconnect();
  window.removeEventListener('resize', measurePanel);
});

function handleApply() {
  const preset = activePreset.value;
  const model = selectedModel.value;
  if (!preset || !model) {
    return;
  }
  emit('apply', { preset, model });
  applied.value = true;
}

function close() {
  emit('update:open', false);
}
</script>

<template>
  <Teleport to="body">
    <Transition
      enter-active-class="transition-transform duration-200 ease-out"
      enter-from-class="translate-x-3"
      leave-active-class="transition-transform duration-150 ease-in"
      leave-to-class="translate-x-3"
    >
      <!-- 层级：抽屉/遮罩 2000 → 面板 2020 → antd 下拉 2050（Select 继承 ZIndexPopupBase + 50） -->
      <!-- Teleport 到 body 后语义色仍继承 :root 上的 --ant-* 变量，无需额外作用域处理；位置由 panelStyle 依据抽屉实测结果给出 -->
      <aside
        v-if="open"
        class="bg-card text-card-foreground border-border fixed top-0 bottom-0 z-[2020] flex flex-col overflow-hidden rounded-l-xl border-l text-sm shadow-2xl"
        :style="panelStyle"
        :aria-label="$t('pages.ai.model.presetPanelTitle')"
      >
        <div class="flex items-start justify-between gap-3 border-b px-4 py-3">
          <div class="min-w-0">
            <div class="flex items-center gap-2">
              <span class="text-base font-medium">
                {{ $t('pages.ai.model.presetPanelTitle') }}
              </span>
              <Tag v-if="applied" color="green">
                {{ $t('pages.ai.model.presetAppliedTag') }}
              </Tag>
            </div>
            <div class="text-muted-foreground mt-0.5 text-sm leading-6">
              {{ $t('pages.ai.model.presetPanelSubtitle') }}
            </div>
          </div>
          <a-button size="small" type="text" @click="close">
            <IconifyIcon class="size-4" icon="lucide:x" />
          </a-button>
        </div>

        <div
          class="min-h-0 flex-1 space-y-4 overflow-y-auto overscroll-contain px-4 py-4"
        >
          <div>
            <div class="text-muted-foreground mb-1.5 text-sm">
              {{ $t('pages.ai.model.presetPurposeLabel') }}
            </div>
            <Segmented v-model:value="purpose" block :options="purposeOptions">
              <template #iconRender="option">
                <AiModelTypeIcon :type="option.value" />
              </template>
            </Segmented>
          </div>

          <div>
            <div class="text-muted-foreground mb-1.5 text-sm">
              {{ $t('pages.ai.model.providerLabel') }}
            </div>
            <Select
              v-model:value="presetKey"
              allow-clear
              class="w-full"
              option-filter-prop="label"
              :options="providerOptions"
              :placeholder="$t('pages.ai.model.presetProviderPlaceholder')"
              show-search
            >
              <template #prefix>
                <IconifyIcon
                  v-if="activePreset"
                  class="size-4"
                  :icon="activePreset.icon"
                />
              </template>
              <template #optionRender="{ option }">
                <div class="flex items-center gap-2">
                  <IconifyIcon
                    class="size-4 shrink-0"
                    :icon="presetIcon(option.value)"
                  />
                  <span class="truncate">{{ option.label }}</span>
                </div>
              </template>
            </Select>
          </div>

          <div>
            <div class="text-muted-foreground mb-1.5 text-sm">
              {{ $t('pages.ai.model.modelNameLabel') }}
            </div>
            <Select
              v-model:value="presetModelName"
              allow-clear
              class="w-full"
              option-filter-prop="label"
              :options="modelOptions"
              :placeholder="$t('pages.ai.model.presetModelPlaceholder')"
              show-search
            >
              <template #optionRender="{ option }">
                <div class="flex flex-col py-0.5">
                  <span class="truncate text-sm">
                    {{ modelFriendly(option.value) }}
                  </span>
                  <span class="text-muted-foreground truncate text-sm">
                    {{ option.value }}
                    <template v-if="modelDimension(option.value)">
                      · {{ modelDimension(option.value) }}
                    </template>
                  </span>
                </div>
              </template>
            </Select>
          </div>

          <div
            v-if="activePreset?.descriptionKey"
            class="text-warning text-sm leading-6"
          >
            {{ $t(activePreset.descriptionKey) }}
          </div>
          <div
            v-if="activePreset && !activePreset.baseUrl"
            class="border-warning/30 bg-warning/10 text-warning rounded-md border px-3 py-2 text-sm leading-6"
          >
            {{ $t('pages.ai.model.presetNoEndpointHint') }}
          </div>
          <a
            v-if="activePreset?.docsUrl"
            class="text-primary inline-block text-sm hover:underline"
            :href="activePreset.docsUrl"
            rel="noopener noreferrer"
            target="_blank"
          >
            {{ $t('pages.ai.model.presetDocsLink') }}
          </a>

          <Divider class="!my-1">
            {{ $t('pages.ai.model.presetPreviewTitle') }}
          </Divider>

          <div
            v-if="activePreset && selectedModel"
            class="rounded-lg border p-3"
          >
            <dl class="grid grid-cols-[84px_1fr] gap-x-3 gap-y-2 text-sm">
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.model.typeLabel') }}
              </dt>
              <dd class="break-words">
                <AiModelTypeLabel :type="purpose" />
              </dd>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.model.endpointLabel') }}
              </dt>
              <dd class="break-all">{{ activePreset.baseUrl }}</dd>
              <dt class="text-muted-foreground">
                {{ $t('pages.ai.model.modelNameLabel') }}
              </dt>
              <dd class="break-all">{{ selectedModel.name }}</dd>
              <template v-if="selectedModel.dimension">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.model.dimensionLabel') }}
                </dt>
                <dd>
                  {{
                    $t('pages.ai.model.dimensionValue', {
                      count: selectedModel.dimension,
                    })
                  }}
                </dd>
              </template>
              <template v-if="activeRerankUrl">
                <dt class="text-muted-foreground">
                  {{ $t('pages.ai.model.presetRequestUrlLabel') }}
                </dt>
                <dd class="break-all">{{ activeRerankUrl }}</dd>
              </template>
            </dl>
          </div>

          <div v-else class="text-muted-foreground text-sm leading-6">
            {{ $t('pages.ai.model.presetSelectRequired') }}
          </div>

          <div
            v-if="loadFailed"
            class="border-destructive/30 bg-destructive/10 text-destructive rounded-md border px-3 py-2 text-sm leading-6"
          >
            {{ $t('pages.ai.model.presetLoadFailed') }}
            <a class="text-primary hover:underline" @click="emit('retry')">
              {{ $t('pages.ai.model.presetRetry') }}
            </a>
          </div>

          <div
            v-else-if="loading"
            class="text-muted-foreground text-sm leading-6"
          >
            {{ $t('pages.ai.model.presetLoading') }}
          </div>

          <div
            v-if="hasExisting"
            class="border-warning/30 bg-warning/10 text-warning rounded-md border px-3 py-2 text-sm leading-6"
          >
            {{ $t('pages.ai.model.presetOverwriteWarning') }}
          </div>
        </div>

        <div class="space-y-2 border-t px-4 py-3">
          <div class="text-muted-foreground text-sm leading-6">
            {{ $t('pages.ai.model.presetHint') }}
          </div>
          <a-button
            block
            :disabled="!selectedModel || loading"
            type="primary"
            @click="handleApply"
          >
            {{
              hasExisting
                ? $t('pages.ai.model.presetApplyOverwrite')
                : $t('pages.ai.model.presetApply')
            }}
          </a-button>
        </div>
      </aside>
    </Transition>
  </Teleport>
</template>
