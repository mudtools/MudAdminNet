<script setup lang="ts">
import type {
  AiAgentConfigSchema,
  AiAgentDraftConfig,
} from '@/api/ai/agent/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  aiAgentConfigSchema,
  aiAgentInfo,
  aiAgentSaveDraft,
  aiAgentUpdateDraft,
  aiAgentVersionInfo,
} from '@/api/ai/agent';
import { aiModelList } from '@/api/ai/model';
import { aiPromptList } from '@/api/ai/prompt';
import { getAiToolList } from '@/api/ai/tool';
import { useVbenModal } from '@/components';
import {
  FormInput,
  FormInputNumber,
  FormSelect,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, Switch } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

type FormData = {
  agentKey: string;
  backgroundImg: string;
  commands: string[];
  description: string;
  knowledgeIds: ID[];
  maxContextChars: number;
  maxMessages: number;
  maxOutputTokens: null | number;
  mcpServerIds: string[];
  modelKey: string;
  name: string;
  noHitReply: string;
  openQuestions: string[];
  openScript: string;
  promptKey: string;
  promptVersion: null | number;
  questionRecommendEnabled: boolean;
  questionRecommendPrompt: string;
  recall: string;
  rerankModelKey: string;
  status: string;
  temperature: null | number;
  threshold: number;
  toolNames: string[];
  topK: number;
  topP: null | number;
  webSearch: boolean;
};

function getDefaultValues(): FormData {
  return {
    agentKey: '',
    backgroundImg: '',
    name: '',
    description: '',
    status: '0',
    modelKey: '',
    promptKey: '',
    promptVersion: null,
    temperature: null,
    topP: null,
    maxOutputTokens: null,
    knowledgeIds: [],
    mcpServerIds: [],
    recall: 'auto',
    topK: 5,
    threshold: 0.2,
    rerankModelKey: '',
    noHitReply: '',
    toolNames: [],
    maxMessages: 20,
    maxContextChars: 24_000,
    openScript: '',
    openQuestions: [],
    commands: [],
    questionRecommendEnabled: true,
    questionRecommendPrompt: '',
    webSearch: false,
  };
}

const isUpdate = ref(false);
const loading = ref(false);
const saving = ref(false);
const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

/** 编辑态定位草稿版本所需的主键与乐观锁版本 */
const agentVersionId = ref<ID>();
const draftVersion = ref<number>();
const assetVersion = ref<number>();

const modelOptions = ref<{ label: string; value: string }[]>([]);
const promptOptions = ref<{ label: string; value: string }[]>([]);
const toolOptions = ref<{ label: string; value: string }[]>([]);
const configSchema = ref<AiAgentConfigSchema>();

function schemaProperty(...path: string[]) {
  let current = configSchema.value;
  for (const key of path) {
    current = current?.properties?.[key];
  }
  return current;
}

const recallOptions = computed(() =>
  (
    schemaProperty('knowledge', 'recall')?.enum ?? ['auto', 'always', 'off']
  ).map((value) => ({ label: String(value), value: String(value) })),
);

const topPMin = computed(
  () =>
    (schemaProperty('parameters', 'topP')?.exclusiveMinimum ?? 0) +
    Number.EPSILON,
);

const title = computed(() =>
  isUpdate.value ? '编辑智能体配置' : '新增智能体',
);

const formRules: AntdFormRules<FormData> = {
  agentKey: [
    { required: true, message: '请输入智能体标识' },
    {
      pattern: /^[a-z][a-z0-9._-]*$/,
      message: '必须以小写字母开头，仅允许小写字母、数字、点、连字符与下划线',
    },
  ],
  name: [
    { required: true, message: '请输入智能体名称' },
    { max: 100, message: '名称不能超过 100 个字符' },
  ],
  modelKey: [{ required: true, message: '请选择模型' }],
  promptKey: [{ required: true, message: '请选择提示词' }],
  openQuestions: [
    {
      validator: async (_rule, value: string[]) => {
        const schema = schemaProperty('basic', 'openQuestions');
        if (
          (value?.length ?? 0) > (schema?.maxItems ?? 20) ||
          value?.some((item) => item.length > (schema?.items?.maxLength ?? 500))
        ) {
          throw new Error(
            `开场问题最多 ${schema?.maxItems ?? 20} 项，每项不能超过 ${schema?.items?.maxLength ?? 500} 个字符`,
          );
        }
      },
    },
  ],
  commands: [
    {
      validator: async (_rule, value: string[]) => {
        const schema = schemaProperty('basic', 'commands');
        if (
          (value?.length ?? 0) > (schema?.maxItems ?? 20) ||
          value?.some((item) => item.length > (schema?.items?.maxLength ?? 100))
        ) {
          throw new Error(
            `快捷指令最多 ${schema?.maxItems ?? 20} 项，每项不能超过 ${schema?.items?.maxLength ?? 100} 个字符`,
          );
        }
      },
    },
  ],
  toolNames: [
    {
      validator: async (_rule, value: string[]) => {
        const schema = schemaProperty('skills', 'toolNames');
        if (
          (value?.length ?? 0) > (schema?.maxItems ?? 100) ||
          value?.some((item) => item.length > (schema?.items?.maxLength ?? 100))
        ) {
          throw new Error(
            `工具最多 ${schema?.maxItems ?? 100} 项，每项标识不能超过 ${schema?.items?.maxLength ?? 100} 个字符`,
          );
        }
      },
    },
  ],
};

const contextRules = computed(() => {
  const schema = schemaProperty('orchestration', 'maxContextChars');
  return [
    {
      type: 'number' as const,
      message: `上下文字符预算必须在 ${schema?.minimum ?? 1000}–${schema?.maximum ?? 1_000_000} 之间`,
      min: schema?.minimum ?? 1000,
      max: schema?.maximum ?? 1_000_000,
      trigger: 'change' as const,
    },
  ];
});

async function loadOptions() {
  const [models, prompts, tools, schema] = await Promise.allSettled([
    aiModelList({ pageSize: 200, status: '0' }),
    aiPromptList({ pageSize: 200 }),
    getAiToolList(),
    aiAgentConfigSchema(),
  ]);
  if (schema.status === 'fulfilled') {
    configSchema.value = schema.value;
  }
  if (models.status === 'fulfilled') {
    modelOptions.value = (models.value?.rows ?? []).map((item) => ({
      label: `${item.displayName}（${item.modelKey}）`,
      value: item.modelKey,
    }));
  }
  if (prompts.status === 'fulfilled') {
    promptOptions.value = (prompts.value?.rows ?? []).map((item) => ({
      label: `${item.name}（${item.promptKey}）`,
      value: item.promptKey,
    }));
  }
  if (tools.status === 'fulfilled') {
    toolOptions.value = (tools.value?.items ?? []).map((item) => ({
      label: item.description
        ? `${item.name} - ${item.description}`
        : item.name,
      value: item.name,
    }));
  }
  if (
    [models, prompts, tools, schema].some(
      (result) => result.status === 'rejected',
    )
  ) {
    window.message.warning('部分关联资产或配置约束读取失败，已保留当前配置');
  }
}

/** 快照/草稿 JSON → 扁平表单（缺字段回退默认值，避免历史配置缺键导致整表空白） */
function applyConfig(json: string | undefined, knowledgeIds?: ID[]) {
  const defaults = getDefaultValues();
  const parentFields = {
    agentKey: formData.value.agentKey,
    name: formData.value.name,
    description: formData.value.description,
    status: formData.value.status,
  };
  if (!json) {
    formData.value = { ...defaults, ...parentFields };
    return;
  }
  let config: AiAgentDraftConfig;
  try {
    config = JSON.parse(json) as AiAgentDraftConfig;
  } catch {
    formData.value = { ...defaults, ...parentFields };
    return;
  }
  formData.value = {
    ...defaults,
    ...parentFields,
    modelKey: config.modelKey ?? '',
    promptKey: config.prompt?.promptKey ?? '',
    promptVersion: config.prompt?.version ?? null,
    temperature: config.parameters?.temperature ?? null,
    topP: config.parameters?.topP ?? null,
    maxOutputTokens: config.parameters?.maxOutputTokens ?? null,
    knowledgeIds: knowledgeIds ?? config.knowledge?.ids ?? [],
    mcpServerIds: config.skills?.mcpServerIds ?? [],
    recall: config.knowledge?.recall ?? defaults.recall,
    topK: config.knowledge?.topK ?? defaults.topK,
    threshold: config.knowledge?.threshold ?? defaults.threshold,
    rerankModelKey: config.knowledge?.rerankModelKey ?? '',
    noHitReply: config.knowledge?.noHitReply ?? '',
    toolNames: config.skills?.toolNames ?? [],
    maxMessages: config.orchestration?.maxMessages ?? defaults.maxMessages,
    maxContextChars:
      config.orchestration?.maxContextChars ?? defaults.maxContextChars,
    openScript: config.basic?.openScript ?? '',
    backgroundImg: config.basic?.backgroundImg ?? '',
    openQuestions: config.basic?.openQuestions ?? [],
    commands: config.basic?.commands ?? [],
    questionRecommendEnabled: config.basic?.questionRecommend?.enabled ?? true,
    questionRecommendPrompt: config.basic?.questionRecommend?.prompt ?? '',
    webSearch: config.basic?.webSearch ?? false,
  };
}

// 提示词版本只对当前标识有效，切换提示词后由发布时重新解析。
function resetPromptVersion() {
  formData.value.promptVersion = null;
}

/** 扁平表单 → 后端 AiAgentDraftConfig（mode 固定 single：运行时不支持其它值） */
function buildConfig(): AiAgentDraftConfig {
  const data = formData.value;
  return {
    mode: 'single',
    modelKey: data.modelKey,
    prompt: {
      promptKey: data.promptKey,
      version: data.promptVersion ?? null,
    },
    parameters: {
      temperature: data.temperature,
      topP: data.topP,
      maxOutputTokens: data.maxOutputTokens,
    },
    knowledge: {
      recall: data.recall || 'auto',
      topK: data.topK,
      threshold: data.threshold,
      rerankModelKey: data.rerankModelKey.trim() || null,
      noHitReply: data.noHitReply.trim() || null,
      ids: data.knowledgeIds,
    },
    skills: {
      toolNames: data.toolNames,
      mcpServerIds: data.mcpServerIds,
    },
    orchestration: {
      maxMessages: data.maxMessages,
      maxContextChars: data.maxContextChars,
    },
    basic: {
      openScript: data.openScript.trim() || null,
      backgroundImg: data.backgroundImg.trim() || null,
      openQuestions: data.openQuestions,
      commands: data.commands,
      questionRecommend: {
        enabled: data.questionRecommendEnabled,
        prompt: data.questionRecommendPrompt.trim() || null,
      },
      webSearch: data.webSearch,
    },
  };
}

const [BasicModal, modalApi] = useVbenModal({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    loading.value = true;
    modalApi.modalLoading(true);
    try {
      const { agentId } = modalApi.getData() as { agentId?: ID };
      agentVersionId.value = undefined;
      draftVersion.value = undefined;
      assetVersion.value = undefined;
      await loadOptions();

      if (agentId) {
        isUpdate.value = true;
        const agent = await aiAgentInfo(agentId);
        assetVersion.value = agent?.version ?? undefined;
        formData.value = {
          ...getDefaultValues(),
          agentKey: agent?.agentKey ?? '',
          name: agent?.name ?? '',
          description: agent?.description ?? '',
          status: agent?.status ?? '0',
        };
        if (agent?.draftVersionId) {
          // 有草稿：直接编辑草稿（带草稿版本乐观锁）
          const draft = await aiAgentVersionInfo(agent.draftVersionId);
          agentVersionId.value = draft?.id;
          draftVersion.value = draft?.version ?? undefined;
          applyConfig(draft?.configJson, draft?.knowledgeIds);
        } else if (agent?.publishedVersionId) {
          // 无草稿（首次发布后/内置资产）：以已发布快照为初始值，保存时由后端新建下一版草稿
          const published = await aiAgentVersionInfo(agent.publishedVersionId);
          applyConfig(published?.configJson, published?.knowledgeIds);
        }
      } else {
        isUpdate.value = false;
        formData.value = getDefaultValues();
      }
    } finally {
      loading.value = false;
      modalApi.modalLoading(false);
    }
    return null;
  },
});

async function handleConfirm() {
  try {
    await formInstance.value?.validate();
    saving.value = true;
    modalApi.lock(true);
    const data = formData.value;
    const base = {
      agentKey: data.agentKey.trim(),
      name: data.name.trim(),
      description: data.description.trim(),
      status: data.status,
      config: buildConfig(),
      knowledgeIds: data.knowledgeIds.length > 0 ? data.knowledgeIds : null,
    };
    if (isUpdate.value) {
      await aiAgentUpdateDraft({
        ...base,
        agentId: modalApi.getData().agentId as ID,
        version: assetVersion.value,
        agentVersionId: agentVersionId.value,
        draftVersion: draftVersion.value,
      });
    } else {
      await aiAgentSaveDraft(base);
    }
    emit('reload');
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    saving.value = false;
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title" :width="960">
    <div v-if="loading" class="text-muted-foreground py-6 text-center text-sm">
      加载中…
    </div>
    <Form
      v-else
      ref="formInstance"
      :label-col="FORM_LABEL_COL"
      :model="formData"
    >
      <div class="text-muted-foreground mb-2 text-xs">基础信息</div>
      <FormItem
        label="智能体标识"
        name="agentKey"
        :rules="formRules.agentKey"
        extra="创建后不可修改"
      >
        <FormInput
          v-model:value="formData.agentKey"
          allow-clear
          :disabled="isUpdate"
          :maxlength="100"
          placeholder="如 knowledge-assistant"
        />
      </FormItem>
      <FormItem label="名称" name="name" :rules="formRules.name">
        <FormInput v-model:value="formData.name" allow-clear :maxlength="100" />
      </FormItem>
      <FormItem label="说明" name="description">
        <TextArea
          v-model:value="formData.description"
          :maxlength="500"
          :rows="2"
          allow-clear
        />
      </FormItem>
      <FormItem label="状态" name="status" extra="停用后助手端不再出现该智能体">
        <FormSelect
          v-model:value="formData.status"
          :options="[
            { label: '启用', value: '0' },
            { label: '停用', value: '1' },
          ]"
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">运行配置</div>
      <FormItem
        label="运行模式"
        name="mode"
        extra="运行时仅支持 single（单智能体），其它模式会被后端拒绝"
      >
        <FormSelect
          disabled
          :options="[{ label: 'single（单智能体）', value: 'single' }]"
          value="single"
        />
      </FormItem>
      <FormItem
        label="模型"
        name="modelKey"
        :rules="formRules.modelKey"
        extra="只列出已启用模型"
      >
        <FormSelect
          v-model:value="formData.modelKey"
          :options="modelOptions"
          allow-clear
          placeholder="请选择模型"
          show-search
        />
      </FormItem>
      <FormItem label="提示词" name="promptKey" :rules="formRules.promptKey">
        <FormSelect
          v-model:value="formData.promptKey"
          :options="promptOptions"
          allow-clear
          placeholder="请选择提示词"
          show-search
          @change="resetPromptVersion"
        />
      </FormItem>
      <FormItem
        label="提示词版本"
        name="promptVersion"
        extra="留空使用发布时的最新版本"
      >
        <FormInputNumber
          v-model:value="formData.promptVersion"
          class="w-full"
          :max="schemaProperty('prompt', 'version')?.maximum ?? 2_147_483_647"
          :min="schemaProperty('prompt', 'version')?.minimum ?? 1"
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">
        采样参数（留空使用模型默认值）
      </div>
      <FormItem label="温度" name="temperature">
        <FormInputNumber
          v-model:value="formData.temperature"
          class="w-full"
          :max="schemaProperty('parameters', 'temperature')?.maximum ?? 2"
          :min="schemaProperty('parameters', 'temperature')?.minimum ?? 0"
          :step="0.1"
        />
      </FormItem>
      <FormItem label="Top P" name="topP">
        <FormInputNumber
          v-model:value="formData.topP"
          class="w-full"
          :max="schemaProperty('parameters', 'topP')?.maximum ?? 1"
          :min="topPMin"
          :step="0.05"
        />
      </FormItem>
      <FormItem label="最大输出 Token" name="maxOutputTokens">
        <FormInputNumber
          v-model:value="formData.maxOutputTokens"
          class="w-full"
          :max="
            schemaProperty('parameters', 'maxOutputTokens')?.maximum ??
            1_000_000
          "
          :min="schemaProperty('parameters', 'maxOutputTokens')?.minimum ?? 1"
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">知识召回</div>
      <FormItem
        label="关联知识库"
        name="knowledgeIds"
        extra="当前设计器保留已有知识引用；新增或调整绑定请后续使用知识库配置"
      >
        <FormSelect
          disabled
          mode="multiple"
          :value="formData.knowledgeIds"
          :options="
            formData.knowledgeIds.map((id) => ({
              label: `知识库 #${id}`,
              value: id,
            }))
          "
          placeholder="暂无关联知识库"
        />
      </FormItem>
      <FormItem label="召回策略" name="recall">
        <FormSelect v-model:value="formData.recall" :options="recallOptions" />
      </FormItem>
      <FormItem label="Top K" name="topK">
        <FormInputNumber
          v-model:value="formData.topK"
          class="w-full"
          :max="schemaProperty('knowledge', 'topK')?.maximum ?? 50"
          :min="schemaProperty('knowledge', 'topK')?.minimum ?? 1"
        />
      </FormItem>
      <FormItem label="相似度阈值" name="threshold">
        <FormInputNumber
          v-model:value="formData.threshold"
          class="w-full"
          :max="schemaProperty('knowledge', 'threshold')?.maximum ?? 1"
          :min="schemaProperty('knowledge', 'threshold')?.minimum ?? 0"
          :step="0.05"
        />
      </FormItem>
      <FormItem label="重排模型" name="rerankModelKey">
        <FormInput
          v-model:value="formData.rerankModelKey"
          allow-clear
          :maxlength="
            schemaProperty('knowledge', 'rerankModelKey')?.maxLength ?? 50
          "
          placeholder="留空表示不重排"
        />
      </FormItem>
      <FormItem label="无命中回复" name="noHitReply">
        <TextArea
          v-model:value="formData.noHitReply"
          :maxlength="
            schemaProperty('knowledge', 'noHitReply')?.maxLength ?? 2000
          "
          :rows="2"
          allow-clear
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">技能与编排</div>
      <FormItem
        label="可用工具"
        name="toolNames"
        :rules="formRules.toolNames"
        extra="实际可见范围还受「工具授权」的角色授权约束"
      >
        <FormSelect
          v-model:value="formData.toolNames"
          mode="multiple"
          :max-count="schemaProperty('skills', 'toolNames')?.maxItems ?? 100"
          :options="toolOptions"
          allow-clear
          placeholder="留空表示不挂载业务工具"
          show-search
        />
      </FormItem>
      <FormItem label="最大消息数" name="maxMessages">
        <FormInputNumber
          v-model:value="formData.maxMessages"
          class="w-full"
          :max="schemaProperty('orchestration', 'maxMessages')?.maximum ?? 200"
          :min="schemaProperty('orchestration', 'maxMessages')?.minimum ?? 1"
        />
      </FormItem>
      <FormItem
        label="上下文预算"
        name="maxContextChars"
        :rules="contextRules"
        extra="字符数，1000–1000000"
      >
        <FormInputNumber
          v-model:value="formData.maxContextChars"
          class="w-full"
          :max="
            schemaProperty('orchestration', 'maxContextChars')?.maximum ??
            1_000_000
          "
          :min="
            schemaProperty('orchestration', 'maxContextChars')?.minimum ?? 1000
          "
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">交互增强</div>
      <FormItem label="开场白" name="openScript">
        <TextArea
          v-model:value="formData.openScript"
          :maxlength="schemaProperty('basic', 'openScript')?.maxLength ?? 2000"
          :rows="2"
          allow-clear
        />
      </FormItem>
      <FormItem label="背景图地址" name="backgroundImg">
        <FormInput
          v-model:value="formData.backgroundImg"
          allow-clear
          :maxlength="
            schemaProperty('basic', 'backgroundImg')?.maxLength ?? 500
          "
          placeholder="留空使用默认背景"
        />
      </FormItem>
      <FormItem
        label="推荐问题"
        name="openQuestions"
        :rules="formRules.openQuestions"
      >
        <FormSelect
          v-model:value="formData.openQuestions"
          mode="tags"
          :max-count="schemaProperty('basic', 'openQuestions')?.maxItems ?? 20"
          :options="[]"
          placeholder="输入后回车添加"
        />
      </FormItem>
      <FormItem label="快捷指令" name="commands" :rules="formRules.commands">
        <FormSelect
          v-model:value="formData.commands"
          mode="tags"
          :max-count="schemaProperty('basic', 'commands')?.maxItems ?? 20"
          :options="[]"
          placeholder="输入后回车添加"
        />
      </FormItem>
      <FormItem label="追问推荐" name="questionRecommendEnabled">
        <Switch v-model:checked="formData.questionRecommendEnabled" />
      </FormItem>
      <FormItem label="追问推荐提示词" name="questionRecommendPrompt">
        <TextArea
          v-model:value="formData.questionRecommendPrompt"
          :maxlength="
            schemaProperty('basic', 'questionRecommend', 'prompt')?.maxLength ??
            2000
          "
          :rows="2"
          allow-clear
        />
      </FormItem>
      <FormItem label="联网搜索" name="webSearch">
        <Switch v-model:checked="formData.webSearch" />
      </FormItem>
    </Form>
    <template #footer>
      <div class="flex justify-end gap-2">
        <a-button @click="modalApi.close()">取消</a-button>
        <a-button :loading="saving" type="primary" @click="handleConfirm"
          >保存草稿</a-button
        >
      </div>
    </template>
  </BasicModal>
</template>
