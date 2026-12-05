<script setup lang="ts">
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type { ProviderModelPreset, ProviderPreset } from './provider-presets';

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
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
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
  missingVersionSegment,
  PROVIDER_PRESETS,
} from './provider-presets';
import { showTestResult } from './test-result';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() =>
  isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add'),
);

type FormData = ReturnType<typeof createAiModelFormValues>;

function getDefaultValues(): FormData {
  return createAiModelFormValues();
}

const isChat = computed(() => formData.value.modelType === 'Chat');
const modelTypeHint = computed(() => {
  switch (formData.value.modelType) {
    case 'Embedding': {
      return 'Embedding 用于知识库向量化，必须填写输出维度；不参与对话候选。';
    }
    case 'Rerank': {
      return 'Rerank 用于知识检索结果重排，需提供兼容 POST /rerank 的端点；不进入对话候选。';
    }
    default: {
      return 'Chat 用于对话；每种类型最多一个默认模型，设默认会替换同类型原默认模型。';
    }
  }
});

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

/** 字典选项在 script 内取好，模板里只做绑定（避免模板内多次调用字典工具） */
const yesNoOptions = getDictOptions(DictEnum.SYS_YES_NO);

/** 推理档位/思考输出（与后端 AiReasoningEfforts/AiReasoningOutputs 稳定码一致）。 */
const reasoningEffortOptions = [
  { label: '关闭（none）', value: 'none' },
  { label: '低（low）', value: 'low' },
  { label: '中（medium）', value: 'medium' },
  { label: '高（high）', value: 'high' },
  { label: '极高（extra_high）', value: 'extra_high' },
];

const reasoningOutputOptions = [
  { label: '不输出（none）', value: 'none' },
  { label: '摘要（summary）', value: 'summary' },
  { label: '完整（full）', value: 'full' },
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
    { required: true, message: $t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value || /^https?:\/\/\S+/.test(value)) {
          return;
        }
        throw new Error(
          '请输入 http(s) 开头的绝对地址，如 https://api.deepseek.com/v1',
        );
      },
    },
  ],
  modelKey: [
    { required: true, message: $t('ui.formRules.required') },
    {
      validator: async (_rule, value) => {
        if (!value || /^[a-z0-9][a-z0-9_-]*$/.test(value)) {
          return;
        }
        throw new Error('只允许小写字母、数字、连字符与下划线');
      },
    },
  ],
  modelName: [{ required: true, message: $t('ui.formRules.required') }],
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
/** 上次自动生成的标识/展示名：仍等于它说明用户没手改，可以继续联动 */
const lastAuto = ref({ displayName: '', modelKey: '' });

const presetOptions = PROVIDER_PRESETS.map((preset) => ({
  label: preset.label,
  value: preset.key,
}));

const providerOptions = PROVIDER_PRESETS.map((preset) => ({
  label: `${preset.label}（${preset.key}）`,
  value: preset.key,
}));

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

const presetModelOptions = computed(() =>
  (activePreset.value?.models ?? []).map((model) => ({
    label: `${model.label}（${model.name}）`,
    value: model.name,
  })),
);

const presetBlockTitle = computed(() =>
  isUpdate.value
    ? '重新套用模板（会覆盖端点与上游模型名）'
    : '快速填充（可选）',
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
  );
  Object.assign(formData.value, next);
  lastAuto.value = { ...auto };
  if (!silent) {
    window.message.success(`已套用 ${preset.label} 模板`);
  }
}

/** 套用只改端点/模型名/供应商（联动标识与展示名），不动密钥、备注等用户输入 */
function handleApplyPreset() {
  const preset = activePreset.value;
  const model = preset?.models.find(
    (item) => item.name === presetModelName.value,
  );
  if (!preset || !model) {
    window.message.warning('请先选择供应商与上游模型');
    return;
  }

  // 已有端点/模型名 = 再次套用会覆盖，先二次确认；首次套用空表单不打扰（矩阵 #2）
  if (formData.value.baseUrl?.trim() || formData.value.modelName?.trim()) {
    window.modal.confirm({
      title: '确认套用模板？',
      content: `将把端点改为 ${preset.baseUrl}、上游模型名改为 ${model.name}。模型标识与展示名仅在未手改时联动。`,
      onOk: () => applyPreset(preset, model),
    });
    return;
  }

  applyPreset(preset, model);
}

watch(presetKey, (key) => {
  const preset = findProviderPreset(key);
  presetModelName.value = preset?.models[0]?.name;
});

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

// ── 连通性测试（保存前测通，不落库） ──────────────────────

const testing = ref(false);

const testDisabled = computed(
  () =>
    testing.value ||
    !isChat.value ||
    !formData.value.baseUrl?.trim() ||
    !formData.value.modelName?.trim(),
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

    const { id, presetKey: incomingPreset } = drawerApi.getData() as {
      id?: number | string;
      presetKey?: string;
    };
    isUpdate.value = !!id;
    // 新增态默认展开快速填充；编辑态收起（避免误覆盖已配好的端点）
    presetExpanded.value = !isUpdate.value;
    presetKey.value = undefined;
    presetModelName.value = undefined;
    lastAuto.value = { displayName: '', modelKey: '' };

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
      // 空态引导传入 presetKey：直接套用第一个模型（用户只需补密钥）
      const preset = findProviderPreset(incomingPreset);
      if (preset) {
        presetKey.value = preset.key;
        presetModelName.value = preset.models[0]?.name;
        if (preset.models[0]) {
          applyPreset(preset, preset.models[0], true);
        }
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
    <div class="bg-muted/40 mb-4 rounded-lg border border-dashed p-3">
      <div class="flex items-center justify-between">
        <span class="text-sm font-medium">{{ presetBlockTitle }}</span>
        <a-button
          size="small"
          type="link"
          @click="presetExpanded = !presetExpanded"
        >
          {{ presetExpanded ? '收起' : '展开' }}
        </a-button>
      </div>
      <div v-if="presetExpanded" class="mt-3 flex flex-col gap-2">
        <div class="flex items-center gap-2">
          <Select
            v-model:value="presetKey"
            allow-clear
            option-filter-prop="label"
            :options="presetOptions"
            placeholder="选择供应商"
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
            套用
          </a-button>
        </div>
        <FormAutoComplete
          v-model:value="presetModelName"
          allow-clear
          class="w-full"
          :options="presetModelOptions"
          placeholder="选择或输入上游模型名"
        />
        <div v-if="activePreset?.note" class="text-xs text-orange-500">
          {{ activePreset.note }}
        </div>
        <a
          v-if="activePreset?.docsUrl"
          class="text-xs"
          :href="activePreset.docsUrl"
          rel="noopener noreferrer"
          target="_blank"
        >
          查看官方文档（端点与模型以官方文档为准）
        </a>
        <div class="text-muted-foreground text-xs">
          套用只填端点/模型名/供应商；密钥、备注等已有输入不会被覆盖。
        </div>
      </div>
    </div>

    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <Divider>基本信息</Divider>
      <FormItem label="模型标识" name="modelKey" :rules="formRules.modelKey">
        <FormInput
          v-model:value="formData.modelKey"
          allow-clear
          class="w-full"
          placeholder="小写字母/数字/-/_，如 deepseek-v4-pro"
        />
      </FormItem>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        请求参数、会话绑定与降级链都引用此值；改标识会清空指向它的降级链
      </div>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem label="展示名" name="displayName">
          <FormInput
            v-model:value="formData.displayName"
            allow-clear
            class="w-full"
            placeholder="留空则使用上游模型名"
          />
        </FormItem>
        <FormItem
          label="模型类型"
          name="modelType"
          :rules="[{ required: true, message: $t('ui.formRules.required') }]"
        >
          <Select
            v-model:value="formData.modelType"
            :options="AI_MODEL_TYPE_OPTIONS"
            class="w-full"
          />
        </FormItem>
      </div>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        {{ modelTypeHint }}
      </div>
      <FormItem label="供应商" name="provider">
        <!-- 手输的自建网关没有预设，输入框内不显示图标 -->
        <FormAutoComplete
          v-model:value="formData.provider"
          allow-clear
          class="w-full"
          :options="providerOptions"
          placeholder="openai / deepseek / qwen / ollama（仅展示与统计）"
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
      <FormItem label="端点" name="baseUrl" :rules="formRules.baseUrl">
        <FormInput
          v-model:value="formData.baseUrl"
          allow-clear
          class="w-full"
          placeholder="https://api.deepseek.com/v1"
        />
      </FormItem>
      <div v-if="endpointHint" class="mb-4 pl-[110px] text-xs text-orange-500">
        端点通常需要带版本段（如 /v1、/v4）；自建网关若自定义路径可忽略此提示
      </div>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          label="上游模型名"
          name="modelName"
          :rules="formRules.modelName"
        >
          <FormInput
            v-model:value="formData.modelName"
            allow-clear
            class="w-full"
            placeholder="deepseek-v4-pro"
          />
        </FormItem>
        <FormItem label="密钥" name="apiKey">
          <FormInputPassword
            v-model:value="formData.apiKey"
            allow-clear
            autocomplete="new-password"
            class="w-full"
            :placeholder="
              isUpdate
                ? `留空表示不修改${formData.apiKeyMasked ? `（当前 ${formData.apiKeyMasked}）` : ''}`
                : 'sk-...（仅本地/内网端点可留空，如 Ollama）'
            "
          />
        </FormItem>
      </div>

      <Divider>运行参数</Divider>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :class="{ 'col-span-2': !isChat }"
          label="超时（秒）"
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
          label="温度"
          name="temperature"
          :rules="formRules.temperature"
        >
          <InputNumber
            v-model:value="formData.temperature"
            class="w-full"
            :max="2"
            :min="0"
            :precision="2"
            placeholder="留空使用供应商默认值"
          />
        </FormItem>
        <FormItem label="TopP" name="topP" :rules="formRules.topP">
          <InputNumber
            v-model:value="formData.topP"
            class="w-full"
            :max="1"
            :min="0.01"
            :precision="2"
            placeholder="范围 (0, 1]"
          />
        </FormItem>
        <FormItem
          label="最大输出 token"
          name="maxOutputTokens"
          :rules="formRules.maxOutputTokens"
        >
          <InputNumber
            v-model:value="formData.maxOutputTokens"
            class="w-full"
            :min="1"
            :precision="0"
            placeholder="留空使用供应商默认值"
          />
        </FormItem>
        <FormItem label="上下文条数" name="maxContextMessages">
          <InputNumber
            v-model:value="formData.maxContextMessages"
            class="w-full"
            :max="200"
            :min="0"
          />
        </FormItem>
        <div v-if="isChat" class="grid grid-cols-2 gap-x-4">
          <FormItem
            label="推理档位"
            name="reasoningEffort"
            extra="部署开启思考后生效"
          >
            <Select
              v-model:value="formData.reasoningEffort"
              :options="reasoningEffortOptions"
              allow-clear
              placeholder="不启用"
            />
          </FormItem>
          <FormItem
            label="思考输出"
            name="reasoningOutput"
            extra="full 需部署放行"
          >
            <Select
              v-model:value="formData.reasoningOutput"
              :options="reasoningOutputOptions"
              allow-clear
              placeholder="不配置"
            />
          </FormItem>
        </div>
      </div>
      <div v-if="isChat" class="text-muted-foreground mb-4 pl-[110px] text-xs">
        上下文条数 0 表示只使用智能体编排预算；非 0 时与编排预算取较小值
      </div>
      <template v-if="isChat">
        <FormItem label="模型指令" name="systemPrompt">
          <TextArea
            v-model:value="formData.systemPrompt"
            allow-clear
            class="w-full"
            :rows="3"
            placeholder="兜底指令：仅当智能体冻结提示词为空时生效"
          />
        </FormItem>
        <div class="grid grid-cols-2 gap-x-4">
          <FormItem label="工具调用" name="supportsTools">
            <RadioGroup
              v-model:value="formData.supportsTools"
              button-style="solid"
              :options="yesNoOptions"
              option-type="button"
            />
          </FormItem>
          <FormItem label="图片输入" name="supportsVision">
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
        label="输出维度"
        name="dimension"
        :rules="formRules.dimension"
      >
        <InputNumber
          v-model:value="formData.dimension"
          class="w-full"
          :min="1"
          :precision="0"
          placeholder="如 1024，必须与上游模型一致"
        />
      </FormItem>
      <div v-else class="text-muted-foreground mb-4 pl-[110px] text-xs">
        Rerank 模型需提供兼容 POST /rerank
        的端点、上游模型名与密钥；在智能体「知识召回」中选择后生效，
        未配置或调用失败时自动降级为融合原顺序。
      </div>

      <Divider>治理策略</Divider>
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem
          :class="{ 'col-span-2': !isChat }"
          label="每日配额"
          name="dailyQuota"
        >
          <InputNumber
            v-model:value="formData.dailyQuota"
            class="w-full"
            :max="100000"
            :min="0"
          />
        </FormItem>
        <FormItem v-if="isChat" label="降级模型" name="fallbackModelKey">
          <Select
            v-model:value="formData.fallbackModelKey"
            allow-clear
            class="w-full"
            :options="fallbackOptions"
            option-filter-prop="label"
            placeholder="不降级"
            show-search
          />
        </FormItem>
      </div>
      <div class="text-muted-foreground mb-4 pl-[110px] text-xs">
        每用户每天调用上限，0 表示不限；超限直接拒绝（不会降级到其它模型）
      </div>
      <div v-if="isChat" class="text-muted-foreground mb-4 pl-[110px] text-xs">
        仅当主模型在"首字节前"失败（连接/超时/上游错误）时单层降级；已产生内容不切换模型
      </div>

      <Divider>状态</Divider>
      <!-- 启停只有 changeStatus 一条写路径（停用默认模型必须被拒绝），编辑态不再暴露，
           避免"改了抽屉里的状态但不生效"这种静默失效 -->
      <div class="grid grid-cols-2 gap-x-4">
        <FormItem v-if="!isUpdate" label="状态" name="status">
          <RadioGroup
            v-model:value="formData.status"
            button-style="solid"
            :options="statusOptions"
            option-type="button"
          />
        </FormItem>
        <FormItem
          :class="{ 'col-span-2': isUpdate }"
          label="是否默认"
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
        启用/停用请在列表中切换（默认模型不可停用）
      </div>
      <div
        v-if="defaultModelDisabled"
        class="text-muted-foreground mb-4 pl-[110px] text-xs"
      >
        停用的模型不能设为默认（启用后再设置）
      </div>
      <FormItem label="备注" name="remark">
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
        测试连接
      </a-button>
    </template>
  </BasicDrawer>
</template>
