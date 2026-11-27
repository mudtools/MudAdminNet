<script setup lang="ts">
import type { AiAgentDraftConfig } from '@/api/ai/agent/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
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
  commands: string[];
  description: string;
  maxContextChars: number;
  maxMessages: number;
  maxOutputTokens: null | number;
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
    name: '',
    description: '',
    status: '0',
    modelKey: '',
    promptKey: '',
    promptVersion: null,
    temperature: null,
    topP: null,
    maxOutputTokens: null,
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
  maxContextChars: [
    {
      type: 'number',
      message: '上下文字符预算必须在 1000–1000000 之间',
      min: 1000,
      max: 1_000_000,
      trigger: 'change',
    },
  ],
};

async function loadOptions() {
  const [models, prompts, tools] = await Promise.all([
    aiModelList({ pageSize: 200, status: '0' }),
    aiPromptList({ pageSize: 200 }),
    getAiToolList(),
  ]);
  modelOptions.value = (models?.rows ?? []).map((item) => ({
    label: `${item.displayName}（${item.modelKey}）`,
    value: item.modelKey,
  }));
  promptOptions.value = (prompts?.rows ?? []).map((item) => ({
    label: `${item.name}（${item.promptKey}）`,
    value: item.promptKey,
  }));
  toolOptions.value = (tools?.items ?? []).map((item) => ({
    label: item.description ? `${item.name} - ${item.description}` : item.name,
    value: item.name,
  }));
}

/** 快照/草稿 JSON → 扁平表单（缺字段回退默认值，避免历史配置缺键导致整表空白） */
function applyConfig(json: string | undefined) {
  const defaults = getDefaultValues();
  if (!json) {
    formData.value = defaults;
    return;
  }
  let config: AiAgentDraftConfig;
  try {
    config = JSON.parse(json) as AiAgentDraftConfig;
  } catch {
    formData.value = defaults;
    return;
  }
  formData.value = {
    ...defaults,
    modelKey: config.modelKey ?? '',
    promptKey: config.prompt?.promptKey ?? '',
    promptVersion: config.prompt?.version ?? null,
    temperature: config.parameters?.temperature ?? null,
    topP: config.parameters?.topP ?? null,
    maxOutputTokens: config.parameters?.maxOutputTokens ?? null,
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
    openQuestions: config.basic?.openQuestions ?? [],
    commands: config.basic?.commands ?? [],
    questionRecommendEnabled: config.basic?.questionRecommend?.enabled ?? true,
    questionRecommendPrompt: config.basic?.questionRecommend?.prompt ?? '',
    webSearch: config.basic?.webSearch ?? false,
  };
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
    },
    skills: {
      toolNames: data.toolNames,
    },
    orchestration: {
      maxMessages: data.maxMessages,
      maxContextChars: data.maxContextChars,
    },
    basic: {
      openScript: data.openScript.trim() || null,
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
          applyConfig(draft?.configJson);
        } else if (agent?.publishedVersionId) {
          // 无草稿（首次发布后/内置资产）：以已发布快照为初始值，保存时由后端新建下一版草稿
          const published = await aiAgentVersionInfo(agent.publishedVersionId);
          applyConfig(published?.configJson);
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
      description: data.description.trim() || null,
      status: data.status,
      config: buildConfig(),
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
          :min="1"
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">
        采样参数（留空使用模型默认值）
      </div>
      <FormItem label="温度" name="temperature">
        <FormInputNumber
          v-model:value="formData.temperature"
          class="w-full"
          :max="2"
          :min="0"
          :step="0.1"
        />
      </FormItem>
      <FormItem label="Top P" name="topP">
        <FormInputNumber
          v-model:value="formData.topP"
          class="w-full"
          :max="1"
          :min="0.01"
          :step="0.05"
        />
      </FormItem>
      <FormItem label="最大输出 Token" name="maxOutputTokens">
        <FormInputNumber
          v-model:value="formData.maxOutputTokens"
          class="w-full"
          :min="1"
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">知识召回</div>
      <FormItem
        label="关联知识库"
        name="knowledgeIds"
        extra="当前版本未提供知识库管理模块，该字段不可配置；召回阈值对已接入知识库的部署生效"
      >
        <FormSelect
          disabled
          mode="multiple"
          :options="[]"
          placeholder="暂不支持（无知识库模块）"
        />
      </FormItem>
      <FormItem label="召回策略" name="recall">
        <FormInput
          v-model:value="formData.recall"
          :maxlength="20"
          placeholder="auto"
        />
      </FormItem>
      <FormItem label="Top K" name="topK">
        <FormInputNumber
          v-model:value="formData.topK"
          class="w-full"
          :max="50"
          :min="1"
        />
      </FormItem>
      <FormItem label="相似度阈值" name="threshold">
        <FormInputNumber
          v-model:value="formData.threshold"
          class="w-full"
          :max="1"
          :min="0"
          :step="0.05"
        />
      </FormItem>
      <FormItem label="重排模型" name="rerankModelKey">
        <FormInput
          v-model:value="formData.rerankModelKey"
          allow-clear
          placeholder="留空表示不重排"
        />
      </FormItem>
      <FormItem label="无命中回复" name="noHitReply">
        <TextArea
          v-model:value="formData.noHitReply"
          :maxlength="500"
          :rows="2"
          allow-clear
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">技能与编排</div>
      <FormItem
        label="可用工具"
        name="toolNames"
        extra="实际可见范围还受「工具授权」的角色授权约束"
      >
        <FormSelect
          v-model:value="formData.toolNames"
          mode="multiple"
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
          :max="200"
          :min="1"
        />
      </FormItem>
      <FormItem
        label="上下文预算"
        name="maxContextChars"
        :rules="formRules.maxContextChars"
        extra="字符数，1000–1000000"
      >
        <FormInputNumber
          v-model:value="formData.maxContextChars"
          class="w-full"
          :min="1000"
          :step="1000"
        />
      </FormItem>

      <div class="text-muted-foreground mt-2 mb-2 text-xs">交互增强</div>
      <FormItem label="开场白" name="openScript">
        <TextArea
          v-model:value="formData.openScript"
          :maxlength="2000"
          :rows="2"
          allow-clear
        />
      </FormItem>
      <FormItem label="推荐问题" name="openQuestions">
        <FormSelect
          v-model:value="formData.openQuestions"
          mode="tags"
          :options="[]"
          placeholder="输入后回车添加"
        />
      </FormItem>
      <FormItem label="快捷指令" name="commands">
        <FormSelect
          v-model:value="formData.commands"
          mode="tags"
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
          :maxlength="2000"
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
