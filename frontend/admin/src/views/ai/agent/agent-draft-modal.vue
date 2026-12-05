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
import { useI18n } from '@mud/ui/locales';
import { Col, Form, FormItem, Row, Switch, TabPane, Tabs } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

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
const domainOptions = computed(() => [
  { label: t('pages.ai.agent.domainAdmin'), value: 'admin' },
  { label: t('pages.ai.agent.domainBiz'), value: 'biz' },
  { label: t('pages.ai.agent.domainApp'), value: 'app' },
]);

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
      stats.push(
        t('pages.ai.agent.readyDocs', {
          ready: item.readyDocumentCount,
          total: item.documentCount ?? 0,
        }),
      );
    }
    if ((item.embeddingDimension ?? 0) > 0) {
      stats.push(
        t('pages.ai.agent.dimension', { count: item.embeddingDimension }),
      );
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
          knowledgeNameCache.value[String(id)] ??
          t('pages.ai.agent.knowledgeUnavailable', { id }),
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
    options.push({
      label: t('pages.ai.agent.mcpUnavailable', { id: value }),
      value,
    });
  }
  return options;
});

/** 已保存但当前不可用的重排模型保留为占位，避免编辑时被静默清空 */
const rerankOptions = computed(() => {
  const options = [...rerankModelOptions.value];
  const key = formData.value.rerankModelKey;
  if (key && !options.some((item) => item.value === key)) {
    options.push({
      label: t('pages.ai.agent.modelUnavailable', { key }),
      value: key,
    });
  }
  return options;
});

const topPMin = computed(
  () => (schemaProperty('parameters', 'topP')?.exclusiveMinimum ?? 0) + 0.01,
);

/** 推理档位与思考输出：空值表示不配置（沿用模型默认）。 */
const reasoningEffortOptions = [
  { label: t('pages.ai.agent.reasoningEffortNone'), value: 'none' },
  { label: t('pages.ai.agent.reasoningEffortLow'), value: 'low' },
  { label: t('pages.ai.agent.reasoningEffortMedium'), value: 'medium' },
  { label: t('pages.ai.agent.reasoningEffortHigh'), value: 'high' },
  { label: t('pages.ai.agent.reasoningEffortExtraHigh'), value: 'extra_high' },
];

const reasoningOutputOptions = [
  { label: t('pages.ai.agent.reasoningOutputNone'), value: 'none' },
  { label: t('pages.ai.agent.reasoningOutputSummary'), value: 'summary' },
  { label: t('pages.ai.agent.reasoningOutputFull'), value: 'full' },
];

const title = computed(() => {
  if (!isUpdate.value) {
    return t('pages.ai.agent.addTitle');
  }
  return isBuiltIn.value
    ? t('pages.ai.agent.editBuiltInTitle')
    : t('pages.ai.agent.editTitle');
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
          t('pages.ai.agent.arrayLimit', {
            label,
            count: maxItems,
            length: maxLength,
          }),
        );
      }
    },
  };
}

const formRules = computed<AntdFormRules<FormData>>(() => ({
  agentKey: [
    { required: true, message: t('pages.ai.agent.agentKeyRequired') },
    {
      pattern: /^[a-z][a-z0-9._-]*$/,
      message: t('pages.ai.agent.agentKeyPattern'),
    },
  ],
  name: [
    { required: true, message: t('pages.ai.agent.nameRequired') },
    { max: 100, message: t('pages.ai.agent.nameMaxLength') },
  ],
  modelKey: [{ required: true, message: t('pages.ai.agent.modelRequired') }],
  promptKey: [{ required: true, message: t('pages.ai.agent.promptRequired') }],
  visibleDomains: [
    {
      type: 'array',
      required: true,
      min: 1,
      message: t('pages.ai.agent.domainRequired'),
    },
  ],
  openQuestions: [
    arrayLimitRule(
      ['basic'],
      'openQuestions',
      { count: 20, length: 500 },
      t('pages.ai.agent.openQuestions'),
    ),
  ],
  commands: [
    arrayLimitRule(
      ['basic'],
      'commands',
      { count: 20, length: 100 },
      t('pages.ai.agent.commands'),
    ),
  ],
  toolNames: [
    arrayLimitRule(
      ['skills'],
      'toolNames',
      { count: 100, length: 100 },
      t('pages.ai.agent.toolNames'),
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
          throw new Error(t('pages.ai.agent.mcpMaxItems', { count: maxItems }));
        }
        if (value?.some((item) => !/^[1-9][0-9]*$/.test(item))) {
          throw new Error(t('pages.ai.agent.mcpIdInvalid'));
        }
      },
    },
  ],
}));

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
      message: t('pages.ai.agent.contextRange', { min, max }),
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
    window.message.warning(t('pages.ai.agent.optionsLoadFailed'));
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
      throw new Error('config must be a JSON object');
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
        title: t('pages.ai.agent.discardChangesTitle'),
        content: t('pages.ai.agent.discardChangesContent'),
        okText: t('pages.ai.agent.discardChangesOk'),
        cancelText: t('pages.ai.agent.continueEditing'),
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
      {{ $t('pages.ai.agent.loading') }}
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
        {{ $t('pages.ai.agent.builtInTip') }}
      </div>
      <Tabs v-model:active-key="activeTab" size="small">
        <TabPane key="basic" :tab="$t('pages.ai.agent.tabBasic')" force-render>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.agentKey')"
                name="agentKey"
                :rules="formRules.agentKey"
                :extra="$t('pages.ai.agent.agentKeyExtra')"
              >
                <FormInput
                  v-model:value="formData.agentKey"
                  allow-clear
                  :disabled="isUpdate"
                  :maxlength="100"
                  :placeholder="$t('pages.ai.agent.agentKeyPlaceholder')"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.name')"
                name="name"
                :rules="formRules.name"
              >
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
                :label="$t('pages.common.status')"
                name="status"
                :extra="$t('pages.ai.agent.statusExtra')"
              >
                <FormSelect
                  v-model:value="formData.status"
                  :options="[
                    { label: $t('pages.ai.agent.enabled'), value: '0' },
                    { label: $t('pages.ai.agent.disabled'), value: '1' },
                  ]"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.visibleDomains')"
                name="visibleDomains"
                :rules="formRules.visibleDomains"
                :extra="$t('pages.ai.agent.visibleDomainsExtra')"
              >
                <FormSelect
                  v-model:value="formData.visibleDomains"
                  mode="multiple"
                  :options="domainOptions"
                  :placeholder="$t('pages.ai.agent.visibleDomainsPlaceholder')"
                />
              </FormItem>
            </Col>
          </Row>
          <FormItem
            :label="$t('pages.ai.agent.description')"
            name="description"
          >
            <TextArea
              v-model:value="formData.description"
              :maxlength="500"
              :rows="3"
              allow-clear
            />
          </FormItem>
        </TabPane>

        <TabPane
          key="runtime"
          :tab="$t('pages.ai.agent.tabRuntime')"
          force-render
        >
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.runtimeMode')"
                name="mode"
                :extra="$t('pages.ai.agent.runtimeModeExtra')"
              >
                <FormSelect
                  disabled
                  :options="[
                    {
                      label: $t('pages.ai.agent.runtimeModeSingle'),
                      value: 'single',
                    },
                  ]"
                  value="single"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.model')"
                name="modelKey"
                :rules="formRules.modelKey"
                :extra="$t('pages.ai.agent.modelExtra')"
              >
                <FormSelect
                  v-model:value="formData.modelKey"
                  :options="modelOptions"
                  allow-clear
                  :placeholder="$t('pages.ai.agent.modelPlaceholder')"
                  show-search
                />
              </FormItem>
            </Col>
          </Row>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.prompt')"
                name="promptKey"
                :rules="formRules.promptKey"
              >
                <FormSelect
                  v-model:value="formData.promptKey"
                  :options="promptOptions"
                  allow-clear
                  :placeholder="$t('pages.ai.agent.promptPlaceholder')"
                  show-search
                  @change="resetPromptVersion"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.promptVersion')"
                name="promptVersion"
                :extra="$t('pages.ai.agent.promptVersionExtra')"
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
            {{ $t('pages.ai.agent.samplingHint') }}
          </div>
          <Row :gutter="16">
            <Col :span="8">
              <FormItem
                :label="$t('pages.ai.agent.temperature')"
                name="temperature"
              >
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
              <FormItem :label="$t('pages.ai.agent.topP')" name="topP">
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
              <FormItem
                :label="$t('pages.ai.agent.maxOutputTokens')"
                name="maxOutputTokens"
              >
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
                :label="$t('pages.ai.agent.reasoningEffortLabel')"
                name="reasoningEffort"
                :extra="$t('pages.ai.agent.reasoningEffortExtra')"
              >
                <FormSelect
                  v-model:value="formData.reasoningEffort"
                  :options="reasoningEffortOptions"
                  allow-clear
                  :placeholder="$t('pages.ai.agent.reasoningEffortPlaceholder')"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.reasoningOutputLabel')"
                name="reasoningOutput"
                :extra="$t('pages.ai.agent.reasoningOutputExtra')"
              >
                <FormSelect
                  v-model:value="formData.reasoningOutput"
                  :options="reasoningOutputOptions"
                  allow-clear
                  :placeholder="$t('pages.ai.agent.reasoningOutputPlaceholder')"
                />
              </FormItem>
            </Col>
          </Row>
        </TabPane>

        <TabPane
          key="knowledge"
          :tab="$t('pages.ai.agent.tabKnowledge')"
          force-render
        >
          <FormItem
            :label="$t('pages.ai.agent.knowledgeIds')"
            name="knowledgeIds"
            :extra="$t('pages.ai.agent.knowledgeExtra')"
          >
            <FormSelect
              v-model:value="formData.knowledgeIds"
              mode="multiple"
              :max-count="schemaLimit(['knowledge'], 'ids', 'maxItems', 100)"
              :filter-option="false"
              :loading="knowledgeSearching"
              :options="knowledgeOptions"
              allow-clear
              :placeholder="$t('pages.ai.agent.knowledgePlaceholder')"
              show-search
              @search="searchKnowledge"
            />
          </FormItem>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.recallEnabled')"
                name="recallEnabled"
                :extra="$t('pages.ai.agent.recallEnabledExtra')"
              >
                <Switch v-model:checked="formData.recallEnabled" />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.strictNoHit')"
                name="strictNoHit"
                :extra="$t('pages.ai.agent.strictNoHitExtra')"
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
                :label="$t('pages.ai.agent.rerankModel')"
                name="rerankModelKey"
                :extra="$t('pages.ai.agent.rerankModelExtra')"
              >
                <FormSelect
                  v-model:value="formData.rerankModelKey"
                  :options="rerankOptions"
                  allow-clear
                  :placeholder="$t('pages.ai.agent.rerankPlaceholder')"
                  show-search
                />
              </FormItem>
            </Col>
          </Row>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem :label="$t('pages.ai.agent.topK')" name="topK">
                <FormInputNumber
                  v-model:value="formData.topK"
                  class="w-full"
                  :max="schemaLimit(['knowledge'], 'topK', 'maximum', 50)"
                  :min="schemaLimit(['knowledge'], 'topK', 'minimum', 1)"
                />
              </FormItem>
            </Col>
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.threshold')"
                name="threshold"
              >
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
          <FormItem :label="$t('pages.ai.agent.noHitReply')" name="noHitReply">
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

        <TabPane
          key="skills"
          :tab="$t('pages.ai.agent.tabSkills')"
          force-render
        >
          <FormItem
            :label="$t('pages.ai.agent.toolNames')"
            name="toolNames"
            :rules="formRules.toolNames"
            :extra="$t('pages.ai.agent.toolNamesExtra')"
          >
            <FormSelect
              v-model:value="formData.toolNames"
              mode="multiple"
              :max-count="schemaLimit(['skills'], 'toolNames', 'maxItems', 100)"
              :options="toolOptions"
              allow-clear
              :placeholder="$t('pages.ai.agent.toolNamesPlaceholder')"
              show-search
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.agent.mcpServers')"
            name="mcpServerIds"
            :rules="formRules.mcpServerIds"
            :extra="$t('pages.ai.agent.mcpServersExtra')"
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
              :placeholder="$t('pages.ai.agent.mcpServersPlaceholder')"
              show-search
            />
          </FormItem>
          <Row :gutter="16">
            <Col :span="12">
              <FormItem
                :label="$t('pages.ai.agent.maxMessages')"
                name="maxMessages"
              >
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
                :label="$t('pages.ai.agent.maxContextChars')"
                name="maxContextChars"
                :rules="contextRules"
                :extra="$t('pages.ai.agent.maxContextCharsExtra')"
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

        <TabPane
          key="interaction"
          :tab="$t('pages.ai.agent.tabInteraction')"
          force-render
        >
          <FormItem :label="$t('pages.ai.agent.openScript')" name="openScript">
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
              <FormItem
                :label="$t('pages.ai.agent.backgroundImg')"
                name="backgroundImg"
              >
                <FormInput
                  v-model:value="formData.backgroundImg"
                  allow-clear
                  :maxlength="
                    schemaLimit(['basic'], 'backgroundImg', 'maxLength', 500)
                  "
                  :placeholder="$t('pages.ai.agent.backgroundImgPlaceholder')"
                />
              </FormItem>
            </Col>
            <Col :span="6">
              <FormItem
                :label="$t('pages.ai.agent.questionRecommendEnabled')"
                name="questionRecommendEnabled"
              >
                <Switch v-model:checked="formData.questionRecommendEnabled" />
              </FormItem>
            </Col>
          </Row>
          <FormItem
            :label="$t('pages.ai.agent.openQuestions')"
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
              :placeholder="$t('pages.ai.agent.tagPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.agent.commands')"
            name="commands"
            :rules="formRules.commands"
          >
            <FormSelect
              v-model:value="formData.commands"
              mode="tags"
              :max-count="schemaLimit(['basic'], 'commands', 'maxItems', 20)"
              :options="[]"
              :placeholder="$t('pages.ai.agent.tagPlaceholder')"
            />
          </FormItem>
          <FormItem
            :label="$t('pages.ai.agent.questionRecommendPrompt')"
            name="questionRecommendPrompt"
            :extra="$t('pages.ai.agent.questionRecommendPromptExtra')"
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
            :label="$t('pages.ai.agent.memoryLabel')"
            name="memoryEnabled"
            :extra="$t('pages.ai.agent.memoryExtra')"
          >
            <Switch v-model:checked="formData.memoryEnabled" />
          </FormItem>
        </TabPane>
      </Tabs>
    </Form>
    <template #footer>
      <div class="flex justify-end gap-2">
        <a-button @click="modalApi.close()">{{
          $t('pages.common.cancel')
        }}</a-button>
        <a-button :loading="saving" type="primary" @click="handleConfirm">{{
          $t('pages.ai.agent.saveDraft')
        }}</a-button>
      </div>
    </template>
  </BasicModal>
</template>
