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

import {
  AI_MODEL_TYPE_OPTIONS,
  createAiModelFormValues,
  normalizeAiModelFormValues,
  validateAiModelFormValues,
} from './model';
import {
  applyProviderPreset,
  findProviderPreset,
  hasPresetForType,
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

// ── 供应商预设（纯前端输入辅助） ────────────────────

const presetExpanded = ref(true);
const presetKey = ref<string>();
const presetModelName = ref<string>();
/** 上次模板自动填充的标识/展示名/模型名：仍等于它说明用户没手改，可以继续联动 */
const lastAuto = ref<AutoFilled>({
  displayName: '',
  modelKey: '',
  modelName: '',
});
/** 上次套用模板的用途：切换用途时据此识别并清理模板来源的配置 */
const lastAutoType = ref<AiModelType>();

const modelTypeLabel = (type: AiModelType) =>
  t(
    AI_MODEL_TYPE_OPTIONS.find((item) => item.value === type)?.label ??
      'pages.ai.model.typeChat',
  );

/** 模板供应商只列当前用途有模板的厂商；无模板的厂商仍可在「供应商」字段手输 */
const presetOptions = computed(() =>
  PROVIDER_PRESETS.filter((preset) =>
    hasPresetForType(preset, formData.value.modelType),
  ).map((preset) => ({
    label: t(preset.labelKey),
    value: preset.key,
  })),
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

const activePreset = computed<ProviderPreset | undefined>(() =>
  findProviderPreset(presetKey.value),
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

/** 模板模型只列当前用途：避免把对话模型套进 Embedding/Rerank 配置 */
const presetModelOptions = computed(() =>
  presetModelsOfType(activePreset.value, formData.value.modelType).map(
    (model) => ({
      label: t('pages.ai.model.providerOption', {
        label: t(model.labelKey),
        key: model.name,
      }),
      value: model.name,
    }),
  ),
);

const presetBlockTitle = computed(() =>
  isUpdate.value
    ? t('pages.ai.model.presetTitleUpdate')
    : t('pages.ai.model.presetTitleCreate'),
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
  presetKey.value = preset.key;
  presetModelName.value = model.name;
  if (!silent) {
    window.message.success(
      t('pages.ai.model.presetApplied', { name: t(preset.labelKey) }),
    );
  }
}

/** 套用模板：同步用途/端点/模型名，Embedding 写入维度，Rerank 清空维度；不动密钥、备注 */
function handleApplyPreset() {
  const preset = activePreset.value;
  const model = presetModelsOfType(preset, formData.value.modelType).find(
    (item) => item.name === presetModelName.value,
  );
  if (!preset || !model) {
    window.message.warning(t('pages.ai.model.presetSelectRequired'));
    return;
  }

  // 已有端点/模型名 = 再次套用会覆盖，先二次确认；首次套用空表单不打扰（矩阵 #2）
  if (formData.value.baseUrl?.trim() || formData.value.modelName?.trim()) {
    window.modal.confirm({
      title: t('pages.ai.model.presetConfirmTitle'),
      content: t('pages.ai.model.presetConfirmContent', {
        type: modelTypeLabel(model.modelType),
        baseUrl: preset.baseUrl,
        modelName: model.name,
      }),
      onOk: () => applyPreset(preset, model),
    });
    return;
  }

  applyPreset(preset, model);
}

watch(presetKey, (key) => {
  const preset = findProviderPreset(key);
  presetModelName.value = presetModelsOfType(
    preset,
    formData.value.modelType,
  )[0]?.name;
});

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
    // 用途变化后，模板供应商/模型可能不再适用：自动切到该用途的第一个模板
    const preset = activePreset.value;
    if (preset) {
      const candidates = presetModelsOfType(preset, modelType);
      if (candidates.length === 0) {
        presetKey.value = undefined;
        presetModelName.value = undefined;
      } else if (
        !candidates.some((model) => model.name === presetModelName.value)
      ) {
        presetModelName.value = candidates[0]?.name;
      }
    }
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
    // 新增态默认展开快速填充；编辑态收起（避免误覆盖已配好的端点）
    presetExpanded.value = !isUpdate.value;
    presetKey.value = undefined;
    presetModelName.value = undefined;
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
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicDrawer :title="title" :size="680">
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

      <div class="bg-muted/40 mb-4 rounded-lg border border-dashed p-3">
        <div class="flex items-center justify-between">
          <span class="text-sm font-medium">{{ presetBlockTitle }}</span>
          <a-button
            size="small"
            type="link"
            @click="presetExpanded = !presetExpanded"
          >
            {{
              presetExpanded
                ? $t('pages.common.collapse')
                : $t('pages.common.expand')
            }}
          </a-button>
        </div>
        <div v-if="presetExpanded" class="mt-3 flex flex-col gap-2">
          <div class="text-muted-foreground text-xs">
            {{
              $t('pages.ai.model.presetCurrentType', {
                type: modelTypeLabel(formData.modelType),
              })
            }}
          </div>
          <div class="flex items-center gap-2">
            <Select
              v-model:value="presetKey"
              allow-clear
              option-filter-prop="label"
              :options="presetOptions"
              :placeholder="$t('pages.ai.model.presetProviderPlaceholder')"
              show-search
              class="flex-1"
            >
              <template #prefix>
                <IconifyIcon
                  v-if="activePreset"
                  :icon="activePreset.icon"
                  class="size-4"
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
            <a-button
              :disabled="!presetModelName"
              type="primary"
              @click="handleApplyPreset"
            >
              {{ $t('pages.ai.model.presetApply') }}
            </a-button>
          </div>
          <FormAutoComplete
            v-model:value="presetModelName"
            allow-clear
            class="w-full"
            :options="presetModelOptions"
            :placeholder="$t('pages.ai.model.presetModelPlaceholder')"
          />
          <div
            v-if="activePreset && presetModelOptions.length === 0"
            class="text-xs text-orange-500"
          >
            {{
              $t('pages.ai.model.presetNoModelForType', {
                type: modelTypeLabel(formData.modelType),
              })
            }}
          </div>
          <div
            v-if="activePreset?.descriptionKey"
            class="text-xs text-orange-500"
          >
            {{ $t(activePreset.descriptionKey) }}
          </div>
          <a
            v-if="activePreset?.docsUrl"
            class="text-xs"
            :href="activePreset.docsUrl"
            rel="noopener noreferrer"
            target="_blank"
          >
            {{ $t('pages.ai.model.presetDocsLink') }}
          </a>
          <div class="text-muted-foreground text-xs">
            {{ $t('pages.ai.model.presetHint') }}
          </div>
        </div>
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
      <div class="grid grid-cols-2 gap-x-4">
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
        <FormItem :label="$t('pages.ai.model.apiKeyLabel')" name="apiKey">
          <FormInputPassword
            v-model:value="formData.apiKey"
            allow-clear
            autocomplete="new-password"
            class="w-full"
            :placeholder="apiKeyPlaceholder"
          />
        </FormItem>
      </div>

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
        <div v-if="isChat" class="grid grid-cols-2 gap-x-4">
          <FormItem
            :label="$t('pages.ai.model.reasoningEffortLabel')"
            name="reasoningEffort"
            :extra="$t('pages.ai.model.reasoningEffortExtra')"
          >
            <Select
              v-model:value="formData.reasoningEffort"
              :options="reasoningEffortOptions"
              allow-clear
              :placeholder="$t('pages.ai.model.reasoningEffortPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.model.reasoningOutputLabel')"
            name="reasoningOutput"
            :extra="$t('pages.ai.model.reasoningOutputExtra')"
          >
            <Select
              v-model:value="formData.reasoningOutput"
              :options="reasoningOutputOptions"
              allow-clear
              :placeholder="$t('pages.ai.model.reasoningOutputPlaceholder')"
            />
          </FormItem>
        </div>
      </div>
      <div v-if="isChat" class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ $t('pages.ai.model.contextMessagesHint') }}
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
      <a-button
        v-if="isChat"
        :disabled="testDisabled"
        :loading="testing"
        @click="handleTest"
      >
        {{ $t('pages.ai.model.testConnection') }}
      </a-button>
    </template>
  </BasicDrawer>
</template>
