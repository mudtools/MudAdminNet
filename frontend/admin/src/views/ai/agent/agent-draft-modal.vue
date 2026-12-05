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
import { aiKnowledgeList } from '@/api/ai/knowledge';
import { aiMcpServerList } from '@/api/ai/mcp-server';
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
import { Col, Form, FormItem, Row, Switch, TabPane, Tabs } from 'antdv-next';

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
  /** 智能体级长期记忆开关（与部署级开关取 AND） */
  memoryEnabled: boolean;
  modelKey: string;
  name: string;
  noHitReply: string;
  openQuestions: string[];
  openScript: string;
  promptKey: string;
  promptVersion: null | number;
  questionRecommendEnabled: boolean;
  questionRecommendPrompt: string;
  /** 推理档位；空 = 不配置（沿用模型默认） */
  reasoningEffort: string;
  /** 思考输出粒度；空 = 不配置 */
  reasoningOutput: string;
  recallEnabled: boolean;
  /** 重排模型标识；空 = 不启用重排，直接使用融合顺序 */
  rerankModelKey: string;
  status: string;
  /** 严格无命中：true=返回兜底话术并短路模型/工具；false=继续通用回答 */
  strictNoHit: boolean;
  temperature: null | number;
  threshold: number;
  toolNames: string[];
  topK: number;
  topP: null | number;
  /** 适用端（admin/biz/app 多选；落库为逗号串） */
  visibleDomains: string[];
};

/** 适用端选项：与后端 SysAiAgent.SupportedDomains 一致 */
const domainOptions = [
  { label: '管理端', value: 'admin' },
  { label: '业务端', value: 'biz' },
  { label: '移动端', value: 'app' },
];

/** 逗号串 → 多选值；空/异常一律回落 admin（与后端默认一致） */
function parseVisibleDomains(value?: null | string): string[] {
  const items = (value ?? '')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean);
  return items.length > 0 ? items : ['admin'];
}

function getDefaultValues(): FormData {
  return {
    visibleDomains: ['admin'],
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
    reasoningEffort: '',
    reasoningOutput: '',
    knowledgeIds: [],
    mcpServerIds: [],
    memoryEnabled: true,
    recallEnabled: true,
    strictNoHit: false,
    rerankModelKey: '',
    topK: 5,
    threshold: 0.2,
    noHitReply: '',
    toolNames: [],
    maxMessages: 20,
    maxContextChars: 24_000,
    openScript: '',
    openQuestions: [],
    commands: [],
    questionRecommendEnabled: true,
    questionRecommendPrompt: '',
  };
}

const isUpdate = ref(false);
const loading = ref(false);
const saving = ref(false);
const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
/** 内置智能体：配置可改，但资产不可删除 */
const isBuiltIn = ref(false);
/** 打开/保存成功时的表单快照，用于关闭前判断是否有未保存修改 */
const initialSnapshot = ref('');

/** 表单分组 Tab；字段较多，单页纵向滚动难以定位 */
type TabKey = 'basic' | 'interaction' | 'knowledge' | 'runtime' | 'skills';

const activeTab = ref<TabKey>('basic');

/** 字段 → 所属 Tab：校验失败时自动切到首个出错字段所在页，避免"看不见的报错" */
const FIELD_TAB: Record<string, TabKey> = {
  agentKey: 'basic',
  name: 'basic',
  description: 'basic',
  status: 'basic',
  visibleDomains: 'basic',
  modelKey: 'runtime',
  promptKey: 'runtime',
  promptVersion: 'runtime',
  temperature: 'runtime',
  topP: 'runtime',
  maxOutputTokens: 'runtime',
  reasoningEffort: 'runtime',
  reasoningOutput: 'runtime',
  knowledgeIds: 'knowledge',
  recallEnabled: 'knowledge',
  strictNoHit: 'knowledge',
  rerankModelKey: 'knowledge',
  topK: 'knowledge',
  threshold: 'knowledge',
  noHitReply: 'knowledge',
  toolNames: 'skills',
  mcpServerIds: 'skills',
  maxMessages: 'skills',
  maxContextChars: 'skills',
  openScript: 'interaction',
  backgroundImg: 'interaction',
  openQuestions: 'interaction',
  commands: 'interaction',
  questionRecommendEnabled: 'interaction',
  questionRecommendPrompt: 'interaction',
  memoryEnabled: 'interaction',
};

function focusFirstError(error: unknown) {
  const fields = (error as { errorFields?: { name?: (number | string)[] }[] })
    ?.errorFields;
  const field = fields?.[0]?.name?.[0];
  const tab = typeof field === 'string' ? FIELD_TAB[field] : undefined;
  if (tab) {
    activeTab.value = tab;
  }
}

function markPristine() {
  initialSnapshot.value = JSON.stringify(formData.value);
}

/** 是否有未保存的修改（关闭弹窗前提示，避免误丢 20+ 个字段的编辑） */
const dirty = computed(
  () => JSON.stringify(formData.value) !== initialSnapshot.value,
);

/** 编辑态定位草稿版本所需的主键与乐观锁版本 */
const agentVersionId = ref<ID>();
const draftVersion = ref<number>();
const assetVersion = ref<number>();

const knowledgeAssets = ref<
  {
    documentCount?: number;
    embeddingDimension?: number;
    id: ID;
    name: string;
    readyDocumentCount?: number;
  }[]
>([]);
const knowledgeNameCache = ref<Record<string, string>>({});
const knowledgeSearching = ref(false);
let knowledgeSearchSeq = 0;
const modelOptions = ref<{ label: string; value: string }[]>([]);
/** 仅 Rerank 类型模型可作为重排模型；与对话模型下拉互不影响 */
const rerankModelOptions = ref<{ label: string; value: string }[]>([]);
const promptOptions = ref<{ label: string; value: string }[]>([]);
const toolOptions = ref<{ label: string; value: string }[]>([]);
const mcpServers = ref<{ endpoint: string; id: ID; name: string }[]>([]);
const configSchema = ref<AiAgentConfigSchema>();

function schemaProperty(...path: string[]) {
  let current = configSchema.value;
  for (const key of path) {
    current = current?.properties?.[key];
  }
  return current;
}

type SchemaConstraint = 'maximum' | 'maxItems' | 'maxLength' | 'minimum';

/**
 * 读取后端 Schema 的数值约束，缺省回退本地兜底值。
 * 统一入口避免每个字段各写一份 `?.maximum ?? 默认值` 造成口径漂移。
 */
function schemaLimit(
  path: string[],
  field: string,
  key: SchemaConstraint,
  fallback: number,
): number {
  const value = schemaProperty(...path, field)?.[key];
  return typeof value === 'number' ? value : fallback;
}

/** Schema 中数组项的长度上限（如 openQuestions / commands） */
function schemaItemLimit(
  path: string[],
  field: string,
  key: 'maxLength',
  fallback: number,
): number {
  const value = schemaProperty(...path, field)?.items?.[key];
  return typeof value === 'number' ? value : fallback;
}

const knowledgeOptions = computed(() => {
  const options = knowledgeAssets.value.map((item) => {
    const stats: string[] = [];
    if (typeof item.readyDocumentCount === 'number') {
      stats.push(`就绪 ${item.readyDocumentCount}/${item.documentCount ?? 0}`);
    }
    if ((item.embeddingDimension ?? 0) > 0) {
      stats.push(`${item.embeddingDimension} 维`);
    }
    return {
      label:
        stats.length > 0 ? `${item.name}（${stats.join(' · ')}）` : item.name,
      value: item.id,
    };
  });
  const availableIds = new Set(options.map((item) => String(item.value)));
  return [
    ...options,
    ...formData.value.knowledgeIds
      .filter((id) => !availableIds.has(String(id)))
      .map((id) => ({
        label:
          knowledgeNameCache.value[String(id)] ?? `知识库 #${id}（不可用）`,
        value: id,
      })),
  ];
});

function applyKnowledgeRows(
  rows:
    | undefined
    | {
        documentCount?: number;
        embeddingDimension?: number;
        id: ID;
        name: string;
        readyDocumentCount?: number;
      }[],
): void {
  const next = rows ?? [];
  const cache = { ...knowledgeNameCache.value };
  for (const item of next) {
    cache[String(item.id)] = item.name;
  }
  knowledgeNameCache.value = cache;
  knowledgeAssets.value = next;
}

async function searchKnowledge(keyword: string) {
  const seq = ++knowledgeSearchSeq;
  knowledgeSearching.value = true;
  try {
    const result = await aiKnowledgeList({
      pageNum: 1,
      pageSize: 50,
      name: keyword.trim() || undefined,
      status: '0',
    });
    if (seq === knowledgeSearchSeq) {
      applyKnowledgeRows(result?.rows ?? []);
    }
  } finally {
    if (seq === knowledgeSearchSeq) {
      knowledgeSearching.value = false;
    }
  }
}

/** 当前列表未返回的已保存引用保留为不可用占位，并按字符串 ID 去重。 */
const mcpServerOptions = computed(() => {
  const options: { label: string; value: string }[] = [];
  const availableIds = new Set<string>();
  for (const item of mcpServers.value) {
    const value = String(item.id);
    if (availableIds.has(value)) {
      continue;
    }
    availableIds.add(value);
    options.push({
      label: `${item.name}（${item.endpoint}）`,
      value,
    });
  }
  for (const id of formData.value.mcpServerIds) {
    const value = String(id);
    if (availableIds.has(value)) {
      continue;
    }
    availableIds.add(value);
    options.push({ label: `MCP 服务 #${value}（不可用）`, value });
  }
  return options;
});

/** 已保存但当前不可用的重排模型保留为占位，避免编辑时被静默清空 */
const rerankOptions = computed(() => {
  const options = [...rerankModelOptions.value];
  const key = formData.value.rerankModelKey;
  if (key && !options.some((item) => item.value === key)) {
    options.push({ label: `模型 ${key}（不可用）`, value: key });
  }
  return options;
});

const topPMin = computed(
  () => (schemaProperty('parameters', 'topP')?.exclusiveMinimum ?? 0) + 0.01,
);

/** 推理档位与思考输出：空值表示不配置（沿用模型默认）。 */
const reasoningEffortOptions = [
  { label: '关闭思考（none）', value: 'none' },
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

const title = computed(() => {
  if (!isUpdate.value) {
    return '新增智能体';
  }
  return isBuiltIn.value ? '编辑智能体配置（内置）' : '编辑智能体配置';
});

/**
 * 数组字段校验：项数上限与单项长度上限均以 Schema 为准，
 * 避免每个字段各写一份硬编码兜底值。
 */
function arrayLimitRule(
  path: string[],
  field: string,
  defaults: { count: number; length: number },
  label: string,
) {
  return {
    validator: async (_rule: unknown, value: string[]) => {
      const maxItems = schemaLimit(path, field, 'maxItems', defaults.count);
      const maxLength = schemaItemLimit(
        path,
        field,
        'maxLength',
        defaults.length,
      );
      if (
        (value?.length ?? 0) > maxItems ||
        value?.some((item) => item.length > maxLength)
      ) {
        throw new Error(
          `${label}最多 ${maxItems} 项，每项不能超过 ${maxLength} 个字符`,
        );
      }
    },
  };
}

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
  visibleDomains: [
    {
      type: 'array',
      required: true,
      min: 1,
      message: '至少选择一个适用端',
    },
  ],
  openQuestions: [
    arrayLimitRule(
      ['basic'],
      'openQuestions',
      { count: 20, length: 500 },
      '开场问题',
    ),
  ],
  commands: [
    arrayLimitRule(
      ['basic'],
      'commands',
      { count: 20, length: 100 },
      '快捷指令',
    ),
  ],
  toolNames: [
    arrayLimitRule(
      ['skills'],
      'toolNames',
      { count: 100, length: 100 },
      '工具',
    ),
  ],
  mcpServerIds: [
    {
      validator: async (_rule, value: string[]) => {
        const maxItems = schemaLimit(
          ['skills'],
          'mcpServerIds',
          'maxItems',
          100,
        );
        if ((value?.length ?? 0) > maxItems) {
          throw new Error(`MCP 服务最多 ${maxItems} 项`);
        }
        if (value?.some((item) => !/^[1-9][0-9]*$/.test(item))) {
          throw new Error('MCP 服务标识必须是大于零的整数字符串');
        }
      },
    },
  ],
};

const contextRules = computed(() => {
  const min = schemaLimit(
    ['orchestration'],
    'maxContextChars',
    'minimum',
    1000,
  );
  const max = schemaLimit(
    ['orchestration'],
    'maxContextChars',
    'maximum',
    1_000_000,
  );
  return [
    {
      type: 'number' as const,
      message: `上下文字符预算必须在 ${min}–${max} 之间`,
      min,
      max,
      trigger: 'change' as const,
    },
  ];
});

async function loadOptions() {
  const [models, prompts, tools, mcpServersResult, knowledge, schema] =
    await Promise.allSettled([
      aiModelList({ pageSize: 200, status: '0' }),
      aiPromptList({ pageSize: 200 }),
      getAiToolList(),
      aiMcpServerList({ pageSize: 200, status: '0' }),
      aiKnowledgeList({ pageNum: 1, pageSize: 50, status: '0' }),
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
    rerankModelOptions.value = (models.value?.rows ?? [])
      .filter((item) => item.modelType === 'Rerank')
      .map((item) => ({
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
  if (mcpServersResult.status === 'fulfilled') {
    mcpServers.value = mcpServersResult.value?.rows ?? [];
  }
  if (knowledge.status === 'fulfilled') {
    applyKnowledgeRows(
      (knowledge.value?.rows ?? []).map((item) => ({
        id: item.id,
        name: item.name,
      })),
    );
  }
  if (
    [models, prompts, tools, mcpServersResult, knowledge, schema].some(
      (result) => result.status === 'rejected',
    )
  ) {
    window.message.warning('部分关联资产或配置约束读取失败，已保留当前配置');
  }
}

/** 快照/草稿 JSON → 扁平表单（缺字段回退默认值，避免历史配置缺键导致整表空白） */
function applyConfig(
  json: string | undefined,
  knowledgeIds?: ID[],
  mcpServerIds?: string[],
) {
  const defaults = getDefaultValues();
  const parentFields = {
    agentKey: formData.value.agentKey,
    name: formData.value.name,
    description: formData.value.description,
    status: formData.value.status,
    visibleDomains: formData.value.visibleDomains,
  };
  const relationFields = {
    knowledgeIds: knowledgeIds ?? formData.value.knowledgeIds,
    mcpServerIds: mcpServerIds ?? formData.value.mcpServerIds,
  };
  if (!json) {
    formData.value = { ...defaults, ...parentFields, ...relationFields };
    return;
  }
  let config: AiAgentDraftConfig;
  try {
    const parsed: unknown = JSON.parse(json);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      throw new Error('配置必须是 JSON 对象');
    }
    config = parsed as AiAgentDraftConfig;
  } catch {
    formData.value = { ...defaults, ...parentFields, ...relationFields };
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
    reasoningEffort: config.parameters?.reasoningEffort ?? '',
    reasoningOutput: config.parameters?.reasoningOutput ?? '',
    knowledgeIds: knowledgeIds ?? config.knowledge?.ids ?? [],
    mcpServerIds: mcpServerIds ?? config.skills?.mcpServerIds ?? [],
    recallEnabled: config.knowledge?.recallEnabled ?? defaults.recallEnabled,
    strictNoHit: config.knowledge?.strictNoHit ?? defaults.strictNoHit,
    rerankModelKey: config.knowledge?.rerankModelKey ?? '',
    topK: config.knowledge?.topK ?? defaults.topK,
    threshold: config.knowledge?.threshold ?? defaults.threshold,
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
    memoryEnabled: config.basic?.memory?.enabled ?? true,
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
      reasoningEffort: data.reasoningEffort || null,
      reasoningOutput: data.reasoningOutput || null,
    },
    knowledge: {
      recallEnabled: data.recallEnabled,
      strictNoHit: data.strictNoHit,
      topK: data.topK,
      threshold: data.threshold,
      noHitReply: data.noHitReply.trim() || null,
      rerankModelKey: data.rerankModelKey.trim() || null,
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
      memory: {
        enabled: data.memoryEnabled,
      },
    },
  };
}

const [BasicModal, modalApi] = useVbenModal({
  /** 有未保存修改时关闭需二次确认，避免误丢整页配置 */
  async onBeforeClose() {
    if (!dirty.value) {
      return true;
    }
    return new Promise<boolean>((resolve) => {
      window.modal.confirm({
        title: '放弃未保存的修改？',
        content: '关闭后本次修改不会写入草稿。',
        okText: '放弃修改',
        cancelText: '继续编辑',
        onCancel: () => resolve(false),
        onOk: () => resolve(true),
      });
    });
  },
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    loading.value = true;
    modalApi.modalLoading(true);
    try {
      const { agentId } = modalApi.getData() as { agentId?: ID };
      activeTab.value = 'basic';
      isBuiltIn.value = false;
      agentVersionId.value = undefined;
      draftVersion.value = undefined;
      assetVersion.value = undefined;
      await loadOptions();

      if (agentId) {
        isUpdate.value = true;
        const agent = await aiAgentInfo(agentId);
        isBuiltIn.value = agent?.isBuiltIn ?? false;
        assetVersion.value = agent?.version ?? undefined;
        formData.value = {
          ...getDefaultValues(),
          agentKey: agent?.agentKey ?? '',
          name: agent?.name ?? '',
          description: agent?.description ?? '',
          status: agent?.status ?? '0',
          visibleDomains: parseVisibleDomains(agent?.visibleDomains),
        };
        if (agent?.draftVersionId) {
          // 有草稿：直接编辑草稿（带草稿版本乐观锁）
          const draft = await aiAgentVersionInfo(agent.draftVersionId);
          agentVersionId.value = draft?.id;
          draftVersion.value = draft?.version ?? undefined;
          applyConfig(
            draft?.configJson,
            draft?.knowledgeIds,
            draft?.mcpServerIds,
          );
        } else if (agent?.publishedVersionId) {
          // 无草稿（首次发布后/内置资产）：以已发布快照为初始值，保存时由后端新建下一版草稿
          const published = await aiAgentVersionInfo(agent.publishedVersionId);
          applyConfig(
            published?.configJson,
            published?.knowledgeIds,
            published?.mcpServerIds,
          );
        }
      } else {
        isUpdate.value = false;
        formData.value = getDefaultValues();
      }
      markPristine();
    } finally {
      loading.value = false;
      modalApi.modalLoading(false);
    }
    return null;
  },
});

/** 保存结果只带版本主键与版本号，资产/草稿乐观锁版本需重新拉取 */
async function refreshLockState(agentId: ID) {
  const agent = await aiAgentInfo(agentId);
  assetVersion.value = agent?.version ?? undefined;
  if (agentVersionId.value) {
    const draft = await aiAgentVersionInfo(agentVersionId.value);
    draftVersion.value = draft?.version ?? undefined;
  }
}

async function handleConfirm() {
  try {
    await formInstance.value?.validate();
  } catch (error) {
    // 校验失败只切换 Tab，不再走保存分支（避免锁定按钮与重复提示）
    focusFirstError(error);
    return;
  }
  try {
    saving.value = true;
    modalApi.lock(true);
    const data = formData.value;
    const base = {
      agentKey: data.agentKey.trim(),
      name: data.name.trim(),
      description: data.description.trim(),
      status: data.status,
      visibleDomains: data.visibleDomains.join(','),
      config: buildConfig(),
      knowledgeIds: data.knowledgeIds.length > 0 ? data.knowledgeIds : null,
    };
    if (isUpdate.value) {
      const agentId = modalApi.getData().agentId as ID;
      // 乐观锁版本缺失（如首次保存后继续编辑）时先补拉，避免无 CAS 提交被后端拒绝
      if (
        assetVersion.value === undefined ||
        (agentVersionId.value && draftVersion.value === undefined)
      ) {
        await refreshLockState(agentId);
      }
      const result = await aiAgentUpdateDraft({
        ...base,
        agentId,
        version: assetVersion.value,
        agentVersionId: agentVersionId.value,
        draftVersion: draftVersion.value,
      });
      // 回写草稿主键；版本号需下次保存前补拉，避免带着过期 CAS 提交
      agentVersionId.value = result?.agentVersionId;
      assetVersion.value = undefined;
      draftVersion.value = undefined;
    } else {
      const result = await aiAgentSaveDraft(base);
      isUpdate.value = true;
      agentVersionId.value = result?.agentVersionId;
      modalApi.setData({ agentId: result?.agentId });
    }
    emit('reload');
    markPristine();
    await modalApi.close();
  } catch (error) {
    // 失败提示由 @mud/core 的响应处理统一弹出，这里只负责复位按钮与弹窗状态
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
      <div
        v-if="isBuiltIn"
        class="text-muted-foreground mb-3 rounded-md border border-dashed px-3 py-2 text-xs"
      >
        内置智能体：可调整配置与提示词，但资产不可删除。
      </div>
      <Tabs v-model:active-key="activeTab" size="small">
        <TabPane key="basic" tab="基础信息" force-render>
          <Row :gutter="16">
            <Col :span="12">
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
            </Col>
            <Col :span="12">
              <FormItem label="名称" name="name" :rules="formRules.name">
                <FormInput
                  v-model:value="formData.name"
                  allow-clear
                  :maxlength="100"
                />
              </FormItem>
            </Col>
          </Row>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                label="状态"
                name="status"
                extra="停用后助手端不再出现该智能体"
              >
                <FormSelect
                  v-model:value="formData.status"
                  :options="[
                    { label: '启用', value: '0' },
                    { label: '停用', value: '1' },
                  ]"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                label="适用端"
                name="visibleDomains"
                :rules="formRules.visibleDomains"
                extra="仅在勾选端的 AI 对话页出现；至少选择一个端"
              >
                <FormSelect
                  v-model:value="formData.visibleDomains"
                  mode="multiple"
                  :options="domainOptions"
                  placeholder="选择可使用的端"
                />
              </FormItem>
            </Col>
          </Row>
          <FormItem label="说明" name="description">
            <TextArea
              v-model:value="formData.description"
              :maxlength="500"
              :rows="3"
              allow-clear
            />
          </FormItem>
        </TabPane>

        <TabPane key="runtime" tab="运行配置" force-render>
          <Row :gutter="16">
            <Col :span="12">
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
            </Col>
            <Col :span="12">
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
            </Col>
          </Row>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                label="提示词"
                name="promptKey"
                :rules="formRules.promptKey"
              >
                <FormSelect
                  v-model:value="formData.promptKey"
                  :options="promptOptions"
                  allow-clear
                  placeholder="请选择提示词"
                  show-search
                  @change="resetPromptVersion"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                label="提示词版本"
                name="promptVersion"
                extra="留空表示发布时取最新版本；填写后会校验提示词当前版本与之一致"
              >
                <FormInputNumber
                  v-model:value="formData.promptVersion"
                  class="w-full"
                  :max="
                    schemaLimit(['prompt'], 'version', 'maximum', 2_147_483_647)
                  "
                  :min="schemaLimit(['prompt'], 'version', 'minimum', 1)"
                />
              </FormItem>
            </Col>
          </Row>
          <div class="text-muted-foreground mb-2 text-xs">
            采样参数（留空使用模型默认值）
          </div>
          <Row :gutter="16">
            <Col :span="8">
              <FormItem label="温度" name="temperature">
                <FormInputNumber
                  v-model:value="formData.temperature"
                  class="w-full"
                  :max="
                    schemaLimit(['parameters'], 'temperature', 'maximum', 2)
                  "
                  :min="
                    schemaLimit(['parameters'], 'temperature', 'minimum', 0)
                  "
                  :step="0.1"
                />
              </FormItem>
            </Col>
            <Col :span="8">
              <FormItem label="Top P" name="topP">
                <FormInputNumber
                  v-model:value="formData.topP"
                  class="w-full"
                  :max="schemaLimit(['parameters'], 'topP', 'maximum', 1)"
                  :min="topPMin"
                  :step="0.05"
                />
              </FormItem>
            </Col>
            <Col :span="8">
              <FormItem label="最大输出 Token" name="maxOutputTokens">
                <FormInputNumber
                  v-model:value="formData.maxOutputTokens"
                  class="w-full"
                  :max="
                    schemaLimit(
                      ['parameters'],
                      'maxOutputTokens',
                      'maximum',
                      1_000_000,
                    )
                  "
                  :min="
                    schemaLimit(['parameters'], 'maxOutputTokens', 'minimum', 1)
                  "
                />
              </FormItem>
            </Col>
          </Row>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                label="推理档位"
                name="reasoningEffort"
                extra="仅在部署开启思考且模型支持推理时生效；不配置则沿用模型默认"
              >
                <FormSelect
                  v-model:value="formData.reasoningEffort"
                  :options="reasoningEffortOptions"
                  allow-clear
                  placeholder="不配置（沿用模型默认）"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                label="思考输出"
                name="reasoningOutput"
                extra="summary 只展示摘要，full 为完整思考链（需部署放行）"
              >
                <FormSelect
                  v-model:value="formData.reasoningOutput"
                  :options="reasoningOutputOptions"
                  allow-clear
                  placeholder="不配置（沿用模型默认）"
                />
              </FormItem>
            </Col>
          </Row>
        </TabPane>

        <TabPane key="knowledge" tab="知识召回" force-render>
          <FormItem
            label="关联知识库"
            name="knowledgeIds"
            extra="仅列出启用知识库；发布时再次校验引用有效性"
          >
            <FormSelect
              v-model:value="formData.knowledgeIds"
              mode="multiple"
              :max-count="schemaLimit(['knowledge'], 'ids', 'maxItems', 100)"
              :filter-option="false"
              :loading="knowledgeSearching"
              :options="knowledgeOptions"
              allow-clear
              placeholder="输入名称远程搜索，留空表示不关联知识库"
              show-search
              @search="searchKnowledge"
            />
          </FormItem>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                label="启用知识召回"
                name="recallEnabled"
                extra="关闭后完全不检索，也不注入无命中提示"
              >
                <Switch v-model:checked="formData.recallEnabled" />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                label="严格无命中"
                name="strictNoHit"
                extra="开启：无命中直接返回兜底话术并跳过模型/工具；关闭：继续通用回答"
              >
                <Switch
                  v-model:checked="formData.strictNoHit"
                  :disabled="!formData.recallEnabled"
                />
              </FormItem>
            </Col>
          </Row>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                label="重排模型"
                name="rerankModelKey"
                extra="仅可选择 Rerank 类型模型；留空表示按融合顺序直接返回"
              >
                <FormSelect
                  v-model:value="formData.rerankModelKey"
                  :options="rerankOptions"
                  allow-clear
                  placeholder="不启用重排"
                  show-search
                />
              </FormItem>
            </Col>
          </Row>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem label="Top K" name="topK">
                <FormInputNumber
                  v-model:value="formData.topK"
                  class="w-full"
                  :max="schemaLimit(['knowledge'], 'topK', 'maximum', 50)"
                  :min="schemaLimit(['knowledge'], 'topK', 'minimum', 1)"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem label="相似度阈值" name="threshold">
                <FormInputNumber
                  v-model:value="formData.threshold"
                  class="w-full"
                  :max="schemaLimit(['knowledge'], 'threshold', 'maximum', 1)"
                  :min="schemaLimit(['knowledge'], 'threshold', 'minimum', 0)"
                  :step="0.05"
                />
              </FormItem>
            </Col>
          </Row>
          <FormItem label="无命中回复" name="noHitReply">
            <TextArea
              v-model:value="formData.noHitReply"
              :maxlength="
                schemaLimit(['knowledge'], 'noHitReply', 'maxLength', 2000)
              "
              :rows="2"
              allow-clear
            />
          </FormItem>
        </TabPane>

        <TabPane key="skills" tab="技能与编排" force-render>
          <FormItem
            label="可用工具"
            name="toolNames"
            :rules="formRules.toolNames"
            extra="实际可见范围还受「工具授权」的角色授权约束"
          >
            <FormSelect
              v-model:value="formData.toolNames"
              mode="multiple"
              :max-count="schemaLimit(['skills'], 'toolNames', 'maxItems', 100)"
              :options="toolOptions"
              allow-clear
              placeholder="留空表示不挂载业务工具"
              show-search
            />
          </FormItem>
          <FormItem
            label="MCP 服务"
            name="mcpServerIds"
            :rules="formRules.mcpServerIds"
            extra="仅列出启用服务；发布时校验引用有效性，运行时还受工具授权约束"
          >
            <FormSelect
              v-model:value="formData.mcpServerIds"
              mode="multiple"
              :max-count="
                schemaLimit(['skills'], 'mcpServerIds', 'maxItems', 100)
              "
              :options="mcpServerOptions"
              :filter-option="
                (input: string, option: { label: string }) =>
                  option.label.toLowerCase().includes(input.toLowerCase())
              "
              allow-clear
              placeholder="留空表示不挂载外部 MCP 工具"
              show-search
            />
          </FormItem>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem label="最大消息数" name="maxMessages">
                <FormInputNumber
                  v-model:value="formData.maxMessages"
                  class="w-full"
                  :max="
                    schemaLimit(
                      ['orchestration'],
                      'maxMessages',
                      'maximum',
                      200,
                    )
                  "
                  :min="
                    schemaLimit(['orchestration'], 'maxMessages', 'minimum', 1)
                  "
                />
              </FormItem>
            </Col>
            <Col :span="12">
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
                    schemaLimit(
                      ['orchestration'],
                      'maxContextChars',
                      'maximum',
                      1_000_000,
                    )
                  "
                  :min="
                    schemaLimit(
                      ['orchestration'],
                      'maxContextChars',
                      'minimum',
                      1000,
                    )
                  "
                />
              </FormItem>
            </Col>
          </Row>
        </TabPane>

        <TabPane key="interaction" tab="交互增强" force-render>
          <FormItem label="开场白" name="openScript">
            <TextArea
              v-model:value="formData.openScript"
              :maxlength="
                schemaLimit(['basic'], 'openScript', 'maxLength', 2000)
              "
              :rows="2"
              allow-clear
            />
          </FormItem>
          <Row :gutter="16">
            <Col :span="18">
              <FormItem label="背景图地址" name="backgroundImg">
                <FormInput
                  v-model:value="formData.backgroundImg"
                  allow-clear
                  :maxlength="
                    schemaLimit(['basic'], 'backgroundImg', 'maxLength', 500)
                  "
                  placeholder="留空使用默认背景"
                />
              </FormItem>
            </Col>
            <Col :span="6">
              <FormItem label="追问推荐" name="questionRecommendEnabled">
                <Switch v-model:checked="formData.questionRecommendEnabled" />
              </FormItem>
            </Col>
          </Row>
          <FormItem
            label="推荐问题"
            name="openQuestions"
            :rules="formRules.openQuestions"
          >
            <FormSelect
              v-model:value="formData.openQuestions"
              mode="tags"
              :max-count="
                schemaLimit(['basic'], 'openQuestions', 'maxItems', 20)
              "
              :options="[]"
              placeholder="输入后回车添加"
            />
          </FormItem>
          <FormItem
            label="快捷指令"
            name="commands"
            :rules="formRules.commands"
          >
            <FormSelect
              v-model:value="formData.commands"
              mode="tags"
              :max-count="schemaLimit(['basic'], 'commands', 'maxItems', 20)"
              :options="[]"
              placeholder="输入后回车添加"
            />
          </FormItem>
          <FormItem
            label="追问推荐提示词"
            name="questionRecommendPrompt"
            extra="仅在追问推荐开启时生效"
          >
            <TextArea
              v-model:value="formData.questionRecommendPrompt"
              :disabled="!formData.questionRecommendEnabled"
              :maxlength="
                schemaLimit(
                  ['basic', 'questionRecommend'],
                  'prompt',
                  'maxLength',
                  2000,
                )
              "
              :rows="2"
              allow-clear
            />
          </FormItem>
          <FormItem
            label="长期记忆"
            name="memoryEnabled"
            extra="与部署级 AI 记忆开关取 AND；关闭后该智能体不召回、不写入长期记忆"
          >
            <Switch v-model:checked="formData.memoryEnabled" />
          </FormItem>
        </TabPane>
      </Tabs>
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
