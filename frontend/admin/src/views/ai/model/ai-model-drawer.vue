<script setup lang="ts">
import type { AiModelType } from '@/api/ai/model/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type {
  AutoFilled,
  ProviderModelPreset,
  ProviderPreset,
} from './provider-presets';

import { computed, ref, watch } from 'vue';

import {
  aiModelAdd,
  aiModelInfo,
  aiModelList,
  aiModelTest,
  aiModelUpdate,
} from '@/api/ai/model';
import { useVbenDrawer } from '@/components';
import {
  FormAutoComplete,
  FormInput,
  FormInputPassword,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Divider,
  Form,
  FormItem,
  InputNumber,
  RadioGroup,
  Select,
} from 'antdv-next';

import AiModelPresetPanel from './ai-model-preset-panel.vue';
import {
  AI_MODEL_TYPE_OPTIONS,
  createAiModelFormValues,
  normalizeAiModelFormValues,
  validateAiModelFormValues,
} from './model';
import {
  applyProviderPreset,
  findProviderPreset,
  missingVersionSegment,
  presetModelsOfType,
  PROVIDER_PRESETS,
  rerankEndpoint,
} from './provider-presets';
import { showTestResult } from './test-result';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const isUpdate = ref(false);
const title = computed(() =>
  isUpdate.value ? t('pages.common.edit') : t('pages.common.add'),
);

type FormData = ReturnType<typeof createAiModelFormValues>;

function getDefaultValues(): FormData {
  return createAiModelFormValues();
}

const isChat = computed(() => formData.value.modelType === 'Chat');
const modelTypeHint = computed(() => {
  switch (formData.value.modelType) {
    case 'Embedding': {
      return t('pages.ai.model.typeEmbeddingHint');
    }
    case 'Rerank': {
      return t('pages.ai.model.typeRerankHint');
    }
    default: {
      return t('pages.ai.model.typeChatHint');
    }
  }
});

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

/** 字典选项在 script 内取好，模板里只做绑定（避免模板内多次调用字典工具） */
const yesNoOptions = getDictOptions(DictEnum.SYS_YES_NO);

/** 推理档位/思考输出（与后端 AiReasoningEfforts/AiReasoningOutputs 稳定码一致）。 */
const reasoningEffortOptions = [
  { label: t('pages.ai.model.reasoningEffortNone'), value: 'none' },
  { label: t('pages.ai.model.reasoningEffortLow'), value: 'low' },
  { label: t('pages.ai.model.reasoningEffortMedium'), value: 'medium' },
  { label: t('pages.ai.model.reasoningEffortHigh'), value: 'high' },
  { label: t('pages.ai.model.reasoningEffortExtraHigh'), value: 'extra_high' },
];

const reasoningOutputOptions = [
  { label: t('pages.ai.model.reasoningOutputNone'), value: 'none' },
  { label: t('pages.ai.model.reasoningOutputSummary'), value: 'summary' },
  { label: t('pages.ai.model.reasoningOutputFull'), value: 'full' },
];
const statusOptions = getDictOptions(DictEnum.SYS_NORMAL_DISABLE);

/** 降级模型候选：其它「已启用」模型（后端也会校验存在且启用，这里只做防呆） */
const fallbackOptions = ref<{ label: string; value: string }[]>([]);

async function loadFallbackOptions(selfKey?: string) {
  try {
    const page = await aiModelList({ pageNum: 1, pageSize: 200 });
    fallbackOptions.value = (page?.rows ?? [])
      .filter(
        (item) =>
          item.status === '0' &&
          (item.modelType ?? 'Chat') === 'Chat' &&
          isChat.value &&
          item.modelKey !== selfKey &&
          item.modelKey !== formData.value.modelKey,
      )
      .map((item) => ({
        label: `${item.displayName}（${item.modelKey}）`,
        value: item.modelKey,
      }));
  } catch {
    // 候选拉取失败不阻断表单：手填由后端校验兜底
    fallbackOptions.value = [];
  }
}

const formRules = ref<AntdFormRules<FormData>>({
  baseUrl: [
    { required: true, message: t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value || /^https?:\/\/\S+/.test(value)) {
          return;
        }
        throw new Error(t('pages.ai.model.baseUrlInvalid'));
      },
    },
  ],
  modelKey: [
    { required: true, message: t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value || /^[a-z0-9][a-z0-9_-]*$/.test(value)) {
          return;
        }
        throw new Error(t('pages.ai.model.modelKeyInvalid'));
      },
    },
  ],
  modelName: [{ required: true, message: t('ui.formRules.required') }],
  dimension: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).dimension;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
  temperature: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).temperature;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
  topP: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).topP;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
  maxOutputTokens: [
    {
      validator: async () => {
        const error = validateAiModelFormValues(formData.value).maxOutputTokens;
        if (error) {
          throw new Error(error);
        }
      },
    },
  ],
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

// ── 供应商预设（非模态面板；模板仅作输入辅助） ──────────

/** 模板助手面板开关：浮在抽屉左侧，表单与面板可同时操作 */
const presetPanelOpen = ref(false);
/** 上次模板自动填充的标识/展示名/模型名：仍等于它说明用户没手改，可以继续联动 */
const lastAuto = ref<AutoFilled>({
  displayName: '',
  modelKey: '',
  modelName: '',
});
/** 上次套用模板的用途：切换用途时据此识别并清理模板来源的配置 */
const lastAutoType = ref<AiModelType>();
/** 表单已有端点/模型名：面板据此提示"套用会覆盖" */
const hasExistingPresetValues = computed(
  () => !!formData.value.baseUrl?.trim() || !!formData.value.modelName?.trim(),
);

const providerOptions = computed(() =>
  PROVIDER_PRESETS.map((preset) => ({
    label: t('pages.ai.model.providerOption', {
      label: t(preset.labelKey),
      key: preset.key,
    }),
    value: preset.key,
  })),
);

const modelTypeOptions = computed(() =>
  AI_MODEL_TYPE_OPTIONS.map((item) => ({
    label: t(item.label),
    value: item.value,
  })),
);

/** 预设图标：按 value 反查，未知供应商返回 undefined（不显示图标） */
function findPresetIcon(key?: unknown) {
  return typeof key === 'string' ? findProviderPreset(key)?.icon : undefined;
}

/**
 * 下拉项图标：兜底图标保证每个选项都有占位，避免有/无图标的行高不一致。
 * 下拉项只来自预设，兜底实际不会命中，仅防御未来手写选项。
 */
function presetIcon(key?: unknown) {
  return findPresetIcon(key) ?? 'lucide:box';
}

/** 供应商输入框左侧图标：手填的自建网关没有对应预设，此时不显示图标 */
const providerPreset = computed(() =>
  findProviderPreset(formData.value.provider),
);

function applyPreset(
  preset: ProviderPreset,
  model: ProviderModelPreset,
  silent = false,
) {
  const { next, auto } = applyProviderPreset(
    formData.value,
    preset,
    model,
    lastAuto.value,
    (key) => t(key),
  );
  // 套用即切换用途，并清掉新类型不支持的字段（温度/工具位/维度等），避免"字段残留但后端拒绝"
  formData.value = normalizeAiModelFormValues(
    { ...formData.value, ...next } as FormData,
    model.modelType,
  );
  lastAuto.value = { ...auto };
  lastAutoType.value = model.modelType;
  if (!silent) {
    window.message.success(
      t('pages.ai.model.presetApplied', { name: t(preset.labelKey) }),
    );
  }
}

/** 模板面板套用：面板内已完成预览与覆盖提示，这里只把结果写入表单 */
function handlePanelApply(payload: {
  model: ProviderModelPreset;
  preset: ProviderPreset;
}) {
  applyPreset(payload.preset, payload.model);
}

/**
 * 手动切换用途：若当前模型名仍来自其它用途的模板，则清空模型名与类型参数。
 * 用户手填的模型名保留（可能是有意配置），由后端领域校验兜底。
 */
function handleModelTypeChange(next: AiModelType) {
  const presetType = lastAutoType.value;
  if (!presetType || presetType === next) {
    return;
  }
  if (formData.value.modelName !== lastAuto.value.modelName) {
    return;
  }
  formData.value.modelName = '';
  formData.value.dimension = null;
  if (formData.value.modelKey === lastAuto.value.modelKey) {
    formData.value.modelKey = '';
  }
  if (formData.value.displayName === lastAuto.value.displayName) {
    formData.value.displayName = '';
  }
  lastAuto.value = { displayName: '', modelKey: '', modelName: '' };
  lastAutoType.value = undefined;
  window.message.warning(t('pages.ai.model.presetTypeChanged'));
}

// ── 表单联动与提示 ────────────────────────────────────────

/** 停用模型不可设为默认（后端同样拒绝），前端直接禁掉，避免走无效错误路径 */
const defaultModelDisabled = computed(() => formData.value.status === '1');

watch(
  () => formData.value.status,
  (status) => {
    if (status === '1') {
      formData.value.isDefault = 'N';
    }
  },
);

watch(
  () => formData.value.modelType,
  (modelType) => {
    formData.value = normalizeAiModelFormValues(formData.value, modelType);
    formInstance.value?.clearValidate();
  },
);

/** 端点缺版本段（如漏写 /v1）只提示不阻断：自建网关路径可能自定义 */
const endpointHint = computed(
  () =>
    !!formData.value.baseUrl && missingVersionSegment(formData.value.baseUrl),
);

/** Rerank 实际请求地址预览：后端缺省自动补 /rerank，提前让管理员看到落点 */
const rerankEndpointHint = computed(() => {
  if (formData.value.modelType !== 'Rerank') {
    return '';
  }
  const url = rerankEndpoint(formData.value.baseUrl);
  return url ? t('pages.ai.model.rerankEndpointPreview', { url }) : '';
});

/** 编辑时留空表示不修改，提示里带上当前掩码便于确认 */
const apiKeyPlaceholder = computed(() => {
  if (!isUpdate.value) {
    return t('pages.ai.model.apiKeyPlaceholderNew');
  }
  return formData.value.apiKeyMasked
    ? t('pages.ai.model.apiKeyPlaceholderKeepMasked', {
        mask: formData.value.apiKeyMasked,
      })
    : t('pages.ai.model.apiKeyPlaceholderKeep');
});

// ── 连通性测试（保存前测通，不落库） ──────────────────────

const testing = ref(false);

const testDisabled = computed(
  () =>
    testing.value ||
    !formData.value.baseUrl?.trim() ||
    !formData.value.modelName?.trim() ||
    // Embedding 必须带维度才能构造有效的向量请求
    (formData.value.modelType === 'Embedding' &&
      !(Number(formData.value.dimension) > 0)),
);

async function handleTest() {
  testing.value = true;
  try {
    // apiKey 留空 + 带 id：后端复用已存密钥（与"编辑时留空 = 不修改"同义）
    const result = await aiModelTest({
      id: formData.value.id,
      baseUrl: formData.value.baseUrl?.trim(),
      modelName: formData.value.modelName?.trim(),
      apiKey: formData.value.apiKey?.trim() || undefined,
      timeoutSeconds: formData.value.timeoutSeconds,
      modelType: formData.value.modelType,
      dimension: formData.value.dimension ?? undefined,
    });
    showTestResult(result);
  } finally {
    testing.value = false;
  }
}

const [BasicDrawer, drawerApi] = useVbenDrawer({
  // 模板面板浮在抽屉遮罩之上（2020），抽屉必须显式声明层级：
  // 否则 Vben 抽屉会退化为 DOM 顺序，遮罩可能盖住浮层；2000 也让面板内的 Select 下拉（2050）在面板之上。
  zIndex: 2000,
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    drawerApi.drawerLoading(true);

    const {
      id,
      presetKey: incomingPreset,
      presetType: incomingType,
    } = drawerApi.getData() as {
      id?: number | string;
      presetKey?: string;
      presetType?: AiModelType;
    };
    isUpdate.value = !!id;
    // 面板每次打开都从关闭开始：用户需要时再主动呼出，避免误覆盖
    presetPanelOpen.value = false;
    lastAuto.value = { displayName: '', modelKey: '', modelName: '' };
    lastAutoType.value = undefined;

    if (isUpdate.value && id) {
      const detail = await aiModelInfo(id);
      formData.value = normalizeAiModelFormValues(
        {
          ...getDefaultValues(),
          ...detail,
          // 编辑时密钥留空 = 不修改（后端显式支持，避免误清空）
          apiKey: '',
          dailyQuota: detail.dailyQuota ?? 0,
          fallbackModelKey: detail.fallbackModelKey ?? null,
          modelType: detail.modelType ?? 'Chat',
          remark: detail.remark ?? '',
        },
        detail.modelType ?? 'Chat',
      );
    } else {
      formData.value = getDefaultValues();
      // 空态引导传入 presetKey + presetType：套用该用途的第一个模板（用户只需补密钥）
      const preset = findProviderPreset(incomingPreset);
      const model =
        presetModelsOfType(preset, incomingType ?? 'Chat')[0] ??
        preset?.models[0];
      if (preset && model) {
        formData.value = normalizeAiModelFormValues(
          { ...formData.value, modelType: model.modelType },
          model.modelType,
        );
        applyPreset(preset, model, true);
      }
    }
    await loadFallbackOptions(formData.value.modelKey);
    await markInitialized();

    drawerApi.drawerLoading(false);
  },
});

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    await formInstance.value?.validate();
    const data = normalizeAiModelFormValues(
      cloneDeep(formData.value),
      formData.value.modelType,
    );
    await (isUpdate.value ? aiModelUpdate(data) : aiModelAdd(data));
    resetInitialized();
    emit('reload');
    drawerApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    drawerApi.lock(false);
  }
}

async function handleClosed() {
  presetPanelOpen.value = false;
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicDrawer :title="title" :size="680">
    <template #extra>
      <a-button
        size="small"
        :type="presetPanelOpen ? 'primary' : 'default'"
        @click="presetPanelOpen = !presetPanelOpen"
      >
        <IconifyIcon class="mr-1 size-3.5" icon="lucide:sparkles" />
        {{ $t('pages.ai.model.presetEntry') }}
      </a-button>
    </template>

    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <Divider>{{ $t('pages.ai.model.sectionBasic') }}</Divider>
      <FormItem
        :label="$t('pages.ai.model.modelKeyLabel')"
        name="modelKey"
        :rules="formRules.modelKey"
      >
        <FormInput
          v-model:value="formData.modelKey"
          allow-clear
          class="w-full"
          :placeholder="$t('pages.ai.model.modelKeyPlaceholder')"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.modelKeyHint') }}
      </div>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :label="$t('pages.ai.model.displayNameLabel')"
          name="displayName"
        >
          <FormInput
            v-model:value="formData.displayName"
            allow-clear
            class="w-full"
            :placeholder="$t('pages.ai.model.displayNamePlaceholder')"
          />
        </FormItem>
        <FormItem
          :label="$t('pages.ai.model.typeLabel')"
          name="modelType"
          :rules="[{ required: true, message: $t('ui.formRules.required') }]"
        >
          <Select
            v-model:value="formData.modelType"
            :options="modelTypeOptions"
            class="w-full"
            @change="handleModelTypeChange"
          />
        </FormItem>
      </div>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ modelTypeHint }}
      </div>

      <FormItem :label="$t('pages.ai.model.providerLabel')" name="provider">
        <!-- 手输的自建网关没有预设，输入框内不显示图标 -->
        <FormAutoComplete
          v-model:value="formData.provider"
          allow-clear
          class="w-full"
          :options="providerOptions"
          :placeholder="$t('pages.ai.model.providerPlaceholder')"
        >
          <template #prefix>
            <IconifyIcon
              v-if="providerPreset"
              :icon="presetIcon(formData.provider)"
              class="size-4"
            />
          </template>
          <template #optionRender="{ option }">
            <div class="flex items-center gap-2">
              <IconifyIcon
                class="size-4 shrink-0"
                :icon="presetIcon(option.value)"
              />
              <span class="truncate">{{ option.label ?? option.value }}</span>
            </div>
          </template>
        </FormAutoComplete>
      </FormItem>
      <FormItem
        :label="$t('pages.ai.model.endpointLabel')"
        name="baseUrl"
        :rules="formRules.baseUrl"
      >
        <FormInput
          v-model:value="formData.baseUrl"
          allow-clear
          class="w-full"
          :placeholder="$t('pages.ai.model.endpointPlaceholder')"
        />
      </FormItem>
      <div v-if="endpointHint" class="mb-4 pl-[110px] text-xs text-orange-500">
        {{ $t('pages.ai.model.endpointHint') }}
      </div>
      <div
        v-if="rerankEndpointHint"
        class="text-muted-foreground mb-4 pl-[110px] text-xs"
      >
        {{ rerankEndpointHint }}
      </div>
      <FormItem
        :label="$t('pages.ai.model.modelNameLabel')"
        name="modelName"
        :rules="formRules.modelName"
      >
        <FormInput
          v-model:value="formData.modelName"
          allow-clear
          class="w-full"
          :placeholder="$t('pages.ai.model.modelNamePlaceholder')"
        />
      </FormItem>
      <!-- 密钥单独一行：占位提示较长（编辑态还带掩码），半列会挤成省略号 -->
      <FormItem :label="$t('pages.ai.model.apiKeyLabel')" name="apiKey">
        <FormInputPassword
          v-model:value="formData.apiKey"
          allow-clear
          autocomplete="new-password"
          class="w-full"
          :placeholder="apiKeyPlaceholder"
        />
      </FormItem>

      <Divider>{{ $t('pages.ai.model.sectionRuntime') }}</Divider>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :class="{ 'col-span-2': !isChat }"
          :label="$t('pages.ai.model.timeoutLabel')"
          name="timeoutSeconds"
        >
          <InputNumber
            v-model:value="formData.timeoutSeconds"
            class="w-full"
            :max="600"
            :min="5"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.temperatureLabel')"
          name="temperature"
          :rules="formRules.temperature"
        >
          <InputNumber
            v-model:value="formData.temperature"
            class="w-full"
            :max="2"
            :min="0"
            :precision="2"
            :placeholder="$t('pages.ai.model.useProviderDefault')"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.topPLabel')"
          name="topP"
          :rules="formRules.topP"
        >
          <InputNumber
            v-model:value="formData.topP"
            class="w-full"
            :max="1"
            :min="0.01"
            :precision="2"
            :placeholder="$t('pages.ai.model.topPPlaceholder')"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.maxOutputTokensLabel')"
          name="maxOutputTokens"
          :rules="formRules.maxOutputTokens"
        >
          <InputNumber
            v-model:value="formData.maxOutputTokens"
            class="w-full"
            :min="1"
            :precision="0"
            :placeholder="$t('pages.ai.model.useProviderDefault')"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :tooltip="$t('pages.ai.model.contextMessagesHint')"
          :label="$t('pages.ai.model.contextMessagesLabel')"
          name="maxContextMessages"
        >
          <InputNumber
            v-model:value="formData.maxContextMessages"
            class="w-full"
            :max="200"
            :min="0"
          />
        </FormItem>
        <!-- 推理参数单独占满一行两列：嵌在单列里会把 Select 压到只剩箭头、说明文字竖排 -->
        <div v-if="isChat" class="col-span-2 grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.model.reasoningEffortLabel')"
            name="reasoningEffort"
            :tooltip="$t('pages.ai.model.reasoningEffortExtra')"
          >
            <Select
              v-model:value="formData.reasoningEffort"
              allow-clear
              class="w-full"
              :options="reasoningEffortOptions"
              :placeholder="$t('pages.ai.model.reasoningEffortPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.model.reasoningOutputLabel')"
            name="reasoningOutput"
            :tooltip="$t('pages.ai.model.reasoningOutputExtra')"
          >
            <Select
              v-model:value="formData.reasoningOutput"
              allow-clear
              class="w-full"
              :options="reasoningOutputOptions"
              :placeholder="$t('pages.ai.model.reasoningOutputPlaceholder')"
            />
          </FormItem>
        </div>
      </div>
      <template v-if="isChat">
        <FormItem
          :label="$t('pages.ai.model.systemPromptLabel')"
          name="systemPrompt"
        >
          <TextArea
            v-model:value="formData.systemPrompt"
            allow-clear
            class="w-full"
            :rows="3"
            :placeholder="$t('pages.ai.model.systemPromptPlaceholder')"
          />
        </FormItem>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.model.supportsToolsLabel')"
            name="supportsTools"
          >
            <RadioGroup
              v-model:value="formData.supportsTools"
              button-style="solid"
              :options="yesNoOptions"
              option-type="button"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.model.supportsVisionLabel')"
            name="supportsVision"
          >
            <RadioGroup
              v-model:value="formData.supportsVision"
              button-style="solid"
              :options="yesNoOptions"
              option-type="button"
            />
          </FormItem>
        </div>
      </template>
      <FormItem
        v-else-if="formData.modelType === 'Embedding'"
        :label="$t('pages.ai.model.dimensionLabel')"
        name="dimension"
        :rules="formRules.dimension"
      >
        <InputNumber
          v-model:value="formData.dimension"
          class="w-full"
          :min="1"
          :precision="0"
          :placeholder="$t('pages.ai.model.dimensionPlaceholder')"
        />
      </FormItem>
      <div v-else class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.rerankHint') }}
      </div>

      <Divider>{{ $t('pages.ai.model.sectionGovernance') }}</Divider>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :class="{ 'col-span-2': !isChat }"
          :label="$t('pages.ai.model.dailyQuotaLabel')"
          name="dailyQuota"
        >
          <InputNumber
            v-model:value="formData.dailyQuota"
            class="w-full"
            :max="100000"
            :min="0"
          />
        </FormItem>
        <FormItem
          v-if="isChat"
          :label="$t('pages.ai.model.fallbackModelLabel')"
          name="fallbackModelKey"
        >
          <Select
            v-model:value="formData.fallbackModelKey"
            allow-clear
            class="w-full"
            :options="fallbackOptions"
            option-filter-prop="label"
            :placeholder="$t('pages.ai.model.fallbackModelPlaceholder')"
            show-search
          />
        </FormItem>
      </div>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.dailyQuotaHint') }}
      </div>
      <div v-if="isChat" class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.fallbackHint') }}
      </div>

      <Divider>{{ $t('pages.ai.model.sectionStatus') }}</Divider>
      <!-- 启停只有 changeStatus 一条写路径（停用默认模型必须被拒绝），编辑态不再暴露，
           避免"改了抽屉里的状态但不生效"这种静默失效 -->
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          v-if="!isUpdate"
          :label="$t('pages.common.status')"
          name="status"
        >
          <RadioGroup
            v-model:value="formData.status"
            button-style="solid"
            :options="statusOptions"
            option-type="button"
          />
        </FormItem>
        <FormItem
          :class="{ 'col-span-2': isUpdate }"
          :label="$t('pages.ai.model.isDefaultLabel')"
          name="isDefault"
        >
          <RadioGroup
            v-model:value="formData.isDefault"
            button-style="solid"
            :disabled="defaultModelDisabled"
            :options="yesNoOptions"
            option-type="button"
          />
        </FormItem>
      </div>
      <div
        v-if="isUpdate"
        class="text-muted-foreground mb-4 pl-[110px] text-xs leading-5"
      >
        {{ $t('pages.ai.model.statusLockedHint') }}
      </div>
      <div
        v-if="defaultModelDisabled"
        class="text-muted-foreground mb-4 pl-[110px] text-xs"
      >
        {{ $t('pages.ai.model.disabledDefaultHint') }}
      </div>
      <FormItem :label="$t('pages.ai.model.remarkLabel')" name="remark">
        <TextArea
          v-model:value="formData.remark"
          allow-clear
          class="w-full"
          :rows="4"
        />
      </FormItem>
    </Form>

    <!-- 测试连接与「确定」同排：测试失败不阻断保存（隔离网络下仍需先落库） -->
    <template #center-footer>
      <a-button :disabled="testDisabled" :loading="testing" @click="handleTest">
        {{ $t('pages.ai.model.testConnection') }}
      </a-button>
    </template>

    <AiModelPresetPanel
      v-model:open="presetPanelOpen"
      :has-existing="hasExistingPresetValues"
      :model-type="formData.modelType"
      @apply="handlePanelApply"
    />
  </BasicDrawer>
</template>
