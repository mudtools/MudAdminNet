<script setup lang="ts">
import type {
  AiAgentConfigSchema,
  AiAgentDraftConfig,
} from '@/api/ai/agent/model';
import type { AiSkill, AiSkillBindInfo } from '@/api/ai/skill/model';
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { AiAgentBasicConfig, AiChatMode } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import type { SkillCard } from './skill-cards';

import { computed, nextTick, ref } from 'vue';

import {
  aiAgentConfigSchema,
  aiAgentInfo,
  aiAgentList,
  aiAgentSaveDraft,
  aiAgentUpdateDraft,
  aiAgentVersionInfo,
} from '@/api/ai/agent';
import { aiMcpServerList } from '@/api/ai/mcp-server';
import { aiModelList } from '@/api/ai/model';
import { aiPromptList } from '@/api/ai/prompt';
import { aiSkillBindInfo, aiSkillList } from '@/api/ai/skill';
import { getAiToolList } from '@/api/ai/tool';
import { useVbenModal } from '@/components';
import {
  FormInput,
  FormInputNumber,
  FormSelect,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { ModelSelect } from '@/components/model-select';
import {
  createKnowledgeSelectorSource,
  knowledgeSelectorColumns,
  knowledgeStatusOptions,
} from '@/components/selectors';
import { BusinessException } from '@mud/contracts/http';
import { formLabelCol } from '@mud/foundation';
import { IconPicker } from '@mud/ui/business/icon-picker';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Col,
  Collapse,
  CollapsePanel,
  Form,
  FormItem,
  Row,
  Segmented,
  Switch,
  TabPane,
  Tabs,
} from 'antdv-next';

import PromptModal from '../prompt/prompt-modal.vue';
import AgentPreviewDialog from './agent-preview-dialog.vue';
import AgentSkillPicker from './agent-skill-picker.vue';
import { matchesSkillKeyword } from './skill-cards';

const emit = defineEmits<{ publish: [agentId: ID]; reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

type FormData = {
  agentKey: string;
  /** 治理配置：是否允许用户在对话页切换模型（PRD DES-04；默认允许） */
  allowModelOverride: boolean;
  backgroundImg: string;
  /** 会话工作模式：default / plan / ask（PRD-23 §3.3，与编排 mode 相互独立） */
  chatMode: AiChatMode;
  commands: string[];
  description: string;
  /** 资产级图标（Iconify 名称，如 lucide:bot）；空串表示未设置 */
  icon: string;
  knowledgeIds: ID[];
  maxContextChars: number;
  maxMessages: number;
  maxOutputTokens: null | number;
  /** 子智能体引用最大深度（1–8；仅 hierarchical 生效，缺省 8） */
  maxReferenceDepth: null | number;
  mcpServerIds: string[];
  /** 智能体级长期记忆开关（与部署级开关取 AND） */
  memoryEnabled: boolean;
  /** 会话工作模式：single / hierarchical（编排） */
  mode: string;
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
  /** 技能版本 ID（运行期按引用版本注入 skill_{name} 工具） */
  skillVersionIds: ID[];
  status: string;
  /** 严格无命中：true=返回兜底话术并短路模型/工具；false=继续通用回答 */
  strictNoHit: boolean;
  /** 已发布子智能体 ID（仅 hierarchical 生效；禁止自身/循环） */
  subAgentIds: ID[];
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
    mode: 'single',
    chatMode: 'default',
    subAgentIds: [],
    skillVersionIds: [],
    agentKey: '',
    backgroundImg: '',
    icon: '',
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
    allowModelOverride: true,
    recallEnabled: true,
    strictNoHit: false,
    rerankModelKey: '',
    topK: 5,
    threshold: 0.2,
    noHitReply: '',
    toolNames: [],
    maxMessages: 20,
    maxContextChars: 24_000,
    maxReferenceDepth: 8,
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

/** 校验失败摘要：字段分散在 5 个 Tab，只靠切页容易"看不见报错" */
const validationError = ref('');
/** 表单容器：校验失败后滚动并聚焦到首个错误字段 */
const formBodyRef = ref<HTMLElement>();

/** 表单分组 Tab；字段较多，单页纵向滚动难以定位 */
type TabKey = 'basic' | 'interaction' | 'knowledge' | 'runtime' | 'skills';

/** 技能分类子页：业务工具 / 技能 / MCP 服务 */
type SkillSubTab = 'mcp' | 'skills' | 'tools';

const activeTab = ref<TabKey>('basic');
const skillSubTab = ref<SkillSubTab>('tools');
const toolKeyword = ref('');
const skillKeyword = ref('');
const mcpKeyword = ref('');

/** 低频分组折叠状态：运行配置高级参数默认展开，编排高级项默认收起 */
const runtimeAdvancedOpen = ref<string[]>(['sampling']);
const orchestrationAdvancedOpen = ref<string[]>([]);

/** 标签列略宽于全局 100px，给提示图标留位置，避免标签与输入框互相挤压 */
const MODAL_LABEL_COL = formLabelCol(132);

/** 技能字段 → 子页：校验失败时同步切到出错字段所在子页 */
const FIELD_SKILL_TAB: Partial<Record<string, SkillSubTab>> = {
  toolNames: 'tools',
  skillVersionIds: 'skills',
  mcpServerIds: 'mcp',
};

/** 字段 → 所属 Tab：校验失败时自动切到首个出错字段所在页，避免"看不见的报错" */
const FIELD_TAB: Record<string, TabKey> = {
  agentKey: 'basic',
  name: 'basic',
  description: 'basic',
  status: 'basic',
  visibleDomains: 'basic',
  chatMode: 'interaction',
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
  subAgentIds: 'skills',
  skillVersionIds: 'skills',
  mode: 'skills',
  maxMessages: 'skills',
  maxContextChars: 'skills',
  maxReferenceDepth: 'skills',
  openScript: 'interaction',
  backgroundImg: 'interaction',
  openQuestions: 'interaction',
  commands: 'interaction',
  questionRecommendEnabled: 'interaction',
  questionRecommendPrompt: 'interaction',
  memoryEnabled: 'interaction',
};

/**
 * 校验失败：切到首个出错字段所在页，给出失败摘要，并滚动聚焦到该字段，
 * 避免"点了保存但看不到哪里错了"。
 */
function focusFirstError(error: unknown) {
  const fields =
    (error as { errorFields?: { name?: (number | string)[] }[] })
      ?.errorFields ?? [];
  validationError.value = t('pages.ai.agent.validationErrorTip', {
    count: fields.length,
  });
  const field = fields[0]?.name?.[0];
  const tab = typeof field === 'string' ? FIELD_TAB[field] : undefined;
  if (tab) {
    activeTab.value = tab;
  }
  const skillSubTabKey =
    typeof field === 'string' ? FIELD_SKILL_TAB[field] : undefined;
  if (skillSubTabKey) {
    skillSubTab.value = skillSubTabKey;
  }
  void nextTick(() => {
    const item = formBodyRef.value?.querySelector('.ant-form-item-has-error');
    item?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    item?.querySelector<HTMLElement>('input, textarea')?.focus();
  });
}

function markPristine() {
  initialSnapshot.value = JSON.stringify(formData.value);
}

/** 是否有未保存的修改（关闭弹窗前提示，避免误丢 20+ 个字段的编辑） */
const dirty = computed(
  () => JSON.stringify(formData.value) !== initialSnapshot.value,
);

/** 编辑态定位草稿版本所需的主键与乐观锁版本 */
const currentAgentId = ref<ID>();
const agentVersionId = ref<ID>();
const draftVersion = ref<number>();
const assetVersion = ref<number>();

/**
 * 数值字段校验：区间以 Schema 为准（缺省回退本地兜底），留空表示不配置（合法）；
 * integer 选项用于提示词版本等必须为整数的字段。
 */
function numberLimitRule(
  path: string[],
  field: string,
  defaults: { max: number; min: number },
  label: string,
  options: { integer?: boolean } = {},
) {
  return {
    validator: async (_rule: unknown, value: null | number) => {
      if (value === null || value === undefined) {
        return;
      }
      const num = Number(value);
      if (Number.isNaN(num)) {
        return;
      }
      const min = schemaLimit(path, field, 'minimum', defaults.min);
      const max = schemaLimit(path, field, 'maximum', defaults.max);
      if (num < min || num > max) {
        throw new Error(t('pages.ai.agent.numberRange', { label, max, min }));
      }
      if (options.integer && !Number.isInteger(num)) {
        throw new Error(t('pages.ai.agent.numberInteger', { label }));
      }
    },
  };
}

const numericRules = computed(() => ({
  temperature: [
    numberLimitRule(
      ['parameters'],
      'temperature',
      { max: 2, min: 0 },
      t('pages.ai.agent.temperature'),
    ),
  ],
  topP: [
    numberLimitRule(
      ['parameters'],
      'topP',
      { max: 1, min: 0.01 },
      t('pages.ai.agent.topP'),
    ),
  ],
  maxOutputTokens: [
    numberLimitRule(
      ['parameters'],
      'maxOutputTokens',
      { max: 1_000_000, min: 1 },
      t('pages.ai.agent.maxOutputTokens'),
    ),
  ],
  promptVersion: [
    numberLimitRule(
      ['prompt'],
      'version',
      { max: 2_147_483_647, min: 1 },
      t('pages.ai.agent.promptVersion'),
      { integer: true },
    ),
  ],
  topK: [
    numberLimitRule(
      ['knowledge'],
      'topK',
      { max: 50, min: 1 },
      t('pages.ai.agent.topK'),
    ),
  ],
  threshold: [
    numberLimitRule(
      ['knowledge'],
      'threshold',
      { max: 1, min: 0 },
      t('pages.ai.agent.threshold'),
    ),
  ],
  maxMessages: [
    numberLimitRule(
      ['orchestration'],
      'maxMessages',
      { max: 200, min: 1 },
      t('pages.ai.agent.maxMessages'),
    ),
  ],
  maxReferenceDepth: [
    numberLimitRule(
      ['orchestration'],
      'maxReferenceDepth',
      { max: 8, min: 1 },
      t('pages.ai.agent.maxReferenceDepth'),
      { integer: true },
    ),
  ],
}));

/** 知识库绑定走通用选择器：名称、状态、文档数均由数据源提供 */
const knowledgeSource = createKnowledgeSelectorSource();
/** 选择器以字符串主键工作，落库字段仍是 ID[]，在边界上做一次归一 */
const knowledgeKeys = computed(() =>
  formData.value.knowledgeIds.map((id) => String(id)),
);
function setKnowledgeIds(value: string | string[] | undefined) {
  // 雪花 ID 超过 JS 安全整数（2^53）：全程保持字符串，一旦 Number() 就会把
  // 57440807573000192 变成 57440807573000190，保存时被后端判为“知识库不存在”
  const ids = Array.isArray(value) ? value : value ? [value] : [];
  formData.value.knowledgeIds = ids;
}

const chatModelList = ref<{ label: string; value: string }[]>([]);
/** 仅 Rerank 类型模型可作为重排模型；与对话模型下拉互不影响 */
const rerankModelOptions = ref<{ label: string; value: string }[]>([]);
const promptList = ref<{ label: string; value: string }[]>([]);
interface SkillToolItem {
  description: string;
  displayName: string;
  granted: boolean;
  name: string;
  requiresGrant: boolean;
  toolKey: string;
}
const skillTools = ref<SkillToolItem[]>([]);
/** 技能 / 子智能体 / MCP 工具在授权页也会出现，这三类另有独立绑定入口 */
const separateToolKeyPrefixes = ['agent:', 'mcp:', 'skill:'];
/** 已授权工具键集合（roleIds 非空）：用于草稿弹窗标注"未授权技能"（普通用户运行期不可见，超管不受影响） */
const grantedSkillToolKeys = ref<Set<string>>(new Set());
/** 工具授权数据是否已成功加载：未加载时不臆断"未授权"，避免误标 */
const skillGrantReady = ref(false);
const mcpServers = ref<{ endpoint: string; id: ID; name: string }[]>([]);
const configSchema = ref<AiAgentConfigSchema>();
/** 启用态技能候选：行 = 技能资产，绑定值为其最新版本 ID */
const skills = ref<AiSkill[]>([]);
/** 已绑定版本的解析结果（仅查询不在候选列表中的版本） */
const skillBindInfos = ref<Record<string, AiSkillBindInfo>>({});
/** 已成功解析过的绑定版本 ID，用于区分「解析失败」与「真正缺失」 */
const resolvedSkillBindingIds = ref<string[]>([]);
/** 可选子智能体：仅已发布、非自身的资产；循环引用由发布体检拦截 */
const subAgents = ref<{ agentId: ID; name: string }[]>([]);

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

const toolMax = computed(() =>
  schemaLimit(['skills'], 'toolNames', 'maxItems', 100),
);
const mcpMax = computed(() =>
  schemaLimit(['skills'], 'mcpServerIds', 'maxItems', 100),
);
const skillMax = computed(() =>
  schemaLimit(['skills'], 'skillVersionIds', 'maxItems', 50),
);

/** 业务工具卡片：只列内置与业务工具，已保存但当前列表未返回的引用保留为失效占位 */
const toolCards = computed<SkillCard[]>(() => {
  const cards: SkillCard[] = [];
  const seen = new Set<string>();
  for (const item of skillTools.value) {
    const isSeparateTool = separateToolKeyPrefixes.some((prefix) =>
      item.toolKey.startsWith(prefix),
    );
    if (isSeparateTool || seen.has(item.name)) {
      continue;
    }
    seen.add(item.name);
    const title = item.displayName.trim() || item.name;
    cards.push({
      value: item.name,
      title,
      subtitle: title === item.name ? '' : item.name,
      description: item.description,
      notGranted: skillGrantReady.value && item.requiresGrant && !item.granted,
    });
  }
  for (const name of formData.value.toolNames) {
    const value = String(name);
    if (seen.has(value)) {
      continue;
    }
    seen.add(value);
    cards.push({
      value,
      title: t('pages.ai.agent.toolUnavailable', { name: value }),
      unavailable: true,
    });
  }
  return cards;
});

/** 版本 ID → 所属技能资产 ID，用于同一技能只允许绑定一个版本 */
const skillVersionSkillMap = computed(() => {
  const map = new Map<string, string>();
  for (const item of skills.value) {
    map.set(String(item.latestVersionId), String(item.id));
  }
  for (const [versionId, info] of Object.entries(skillBindInfos.value)) {
    if (info.skillId) {
      map.set(versionId, String(info.skillId));
    }
  }
  return map;
});

/** 技能卡片：候选取技能最新版本，已绑定旧版本按 bind-info 区分可升级/停用/已删除 */
const skillCards = computed<SkillCard[]>(() => {
  const cards: SkillCard[] = [];
  const seen = new Set<string>();
  for (const item of skills.value) {
    const value = String(item.latestVersionId);
    if (seen.has(value)) {
      continue;
    }
    seen.add(value);
    cards.push({
      value,
      title: item.name,
      subtitle: `v${item.latestVersionNo}`,
      description: item.description,
      skillId: String(item.id),
      // 未授权技能：普通用户运行期看不到该工具（超管旁路），在卡片上标注并引导去「工具授权」授权
      notGranted:
        skillGrantReady.value &&
        !grantedSkillToolKeys.value.has(`skill:${item.name}`),
    });
  }
  for (const id of formData.value.skillVersionIds) {
    const value = String(id);
    if (seen.has(value)) {
      continue;
    }
    seen.add(value);
    const info = skillBindInfos.value[value];
    if (!info) {
      cards.push({
        value,
        title: t('pages.ai.agent.skillUnavailable', { id: value }),
        unavailable: true,
      });
      continue;
    }
    const deleted = info.deleted;
    const disabled = !deleted && info.skillStatus === '1';
    const outdated =
      !deleted &&
      !disabled &&
      Boolean(info.latestVersionId) &&
      String(info.latestVersionId) !== value;
    const title =
      info.skillName.trim() || t('pages.ai.agent.skillUnknown', { id: value });
    cards.push({
      value,
      title,
      subtitle: info.versionNo > 0 ? `v${info.versionNo}` : undefined,
      description: info.description,
      skillId: info.skillId ? String(info.skillId) : undefined,
      notGranted:
        !deleted && Boolean(info.skillName) && skillGrantReady.value
          ? !grantedSkillToolKeys.value.has(`skill:${info.skillName}`)
          : undefined,
      deleted,
      disabled,
      outdated,
      latestVersionId: outdated ? String(info.latestVersionId) : undefined,
      latestVersionNo: outdated
        ? (info.latestVersionNo ?? undefined)
        : undefined,
      unavailable: deleted,
    });
  }
  return cards;
});

/** MCP 服务卡片：按字符串 ID 去重，不可用引用保留占位 */
const mcpCards = computed<SkillCard[]>(() => {
  const cards: SkillCard[] = [];
  const seen = new Set<string>();
  for (const item of mcpServers.value) {
    const value = String(item.id);
    if (seen.has(value)) {
      continue;
    }
    seen.add(value);
    cards.push({
      value,
      title: item.name,
      subtitle: item.endpoint,
    });
  }
  for (const id of formData.value.mcpServerIds) {
    const value = String(id);
    if (seen.has(value)) {
      continue;
    }
    seen.add(value);
    cards.push({
      value,
      title: t('pages.ai.agent.mcpUnavailable', { id: value }),
      unavailable: true,
    });
  }
  return cards;
});

const filteredToolCards = computed(() =>
  toolCards.value.filter((card) =>
    matchesSkillKeyword(
      toolKeyword.value,
      card.title,
      card.subtitle,
      card.description,
    ),
  ),
);
const filteredSkillCards = computed(() =>
  skillCards.value.filter((card) =>
    matchesSkillKeyword(
      skillKeyword.value,
      card.title,
      card.subtitle,
      card.description,
    ),
  ),
);
const filteredMcpCards = computed(() =>
  mcpCards.value.filter((card) =>
    matchesSkillKeyword(mcpKeyword.value, card.title, card.subtitle),
  ),
);

const skillTabLabels = computed(() => ({
  tools: `${t('pages.ai.agent.skillTabTools')} (${formData.value.toolNames.length})`,
  skills: `${t('pages.ai.agent.skillTabSkills')} (${formData.value.skillVersionIds.length})`,
  mcp: `${t('pages.ai.agent.skillTabMcp')} (${formData.value.mcpServerIds.length})`,
}));

const skillSubTabOptions = computed(() => [
  { label: skillTabLabels.value.tools, value: 'tools' },
  { label: skillTabLabels.value.skills, value: 'skills' },
  { label: skillTabLabels.value.mcp, value: 'mcp' },
]);

/** 选择器以字符串主键工作，落库字段仍是 ID[]，在边界上做一次归一；同一技能只保留一个版本 */
const skillKeys = computed({
  get: () => formData.value.skillVersionIds.map((id) => String(id)),
  set: (value: string[]) => {
    const previous = new Set(formData.value.skillVersionIds.map(String));
    let next = value.map((id) => String(id));
    const added = next.filter((id) => !previous.has(id));
    for (const id of added) {
      const skillId = skillVersionSkillMap.value.get(id);
      if (!skillId) {
        continue;
      }
      next = next.filter(
        (candidate) =>
          candidate === id ||
          skillVersionSkillMap.value.get(candidate) !== skillId,
      );
    }
    formData.value.skillVersionIds = next;
  },
});

/** 旧版本一键升级：替换为技能最新版本，并保持同一技能单版本约束 */
function upgradeSkill(card: SkillCard) {
  const targetId = card.latestVersionId;
  if (!targetId || targetId === card.value) {
    return;
  }
  const next = formData.value.skillVersionIds
    .map((id) => String(id))
    .filter((id) => {
      if (id === card.value) {
        return false;
      }
      if (
        card.skillId &&
        id !== targetId &&
        skillVersionSkillMap.value.get(id) === card.skillId
      ) {
        return false;
      }
      return true;
    });
  if (!next.includes(targetId)) {
    next.push(targetId);
  }
  formData.value.skillVersionIds = [...new Set(next)];
}

/** 解析已选但不在候选列表中的技能版本状态 */
async function resolveSkillBindings() {
  const candidateIds = new Set(
    skills.value.map((item) => String(item.latestVersionId)),
  );
  const resolved = new Set(resolvedSkillBindingIds.value);
  const missing = [
    ...new Set(formData.value.skillVersionIds.map((id) => String(id))),
  ].filter((id) => !candidateIds.has(id) && !resolved.has(id));
  if (missing.length === 0) {
    return;
  }
  try {
    const infos = await aiSkillBindInfo(missing);
    const next = { ...skillBindInfos.value };
    for (const info of infos) {
      next[String(info.versionId)] = info;
    }
    skillBindInfos.value = next;
    resolvedSkillBindingIds.value = [
      ...new Set([...resolvedSkillBindingIds.value, ...missing]),
    ];
  } catch (error) {
    console.error(error);
    window.message.warning(t('pages.ai.agent.skillBindingsLoadFailed'));
  }
}

/** 子智能体选项排除自身；已保存但当前不可选的引用保留占位并提示需处理 */
const subAgentOptions = computed(() => {
  const selfId = isUpdate.value ? currentAgentId.value : undefined;
  const options: { label: string; value: string }[] = [];
  const seen = new Set<string>();
  for (const item of subAgents.value) {
    if (selfId !== undefined && String(item.agentId) === String(selfId)) {
      continue;
    }
    const value = String(item.agentId);
    if (seen.has(value)) {
      continue;
    }
    seen.add(value);
    options.push({ label: item.name, value });
  }
  for (const id of formData.value.subAgentIds) {
    const value = String(id);
    if (seen.has(value)) {
      continue;
    }
    seen.add(value);
    options.push({
      label: t('pages.ai.agent.subAgentUnavailable', { id: value }),
      value,
    });
  }
  return options;
});

/** 选项是否已加载完成：加载期间不做失效判定，避免把正常引用误报为失效 */
const optionsReady = ref(false);

/** 已保存但当前不可用的引用：仅在选项就绪后参与判定与提示 */
const invalidMcpIds = computed(() =>
  optionsReady.value
    ? formData.value.mcpServerIds.filter(
        (id) =>
          !mcpServers.value.some((item) => String(item.id) === String(id)),
      )
    : [],
);
const invalidSkillVersionIds = computed(() => {
  if (!optionsReady.value) {
    return [];
  }
  const candidateIds = new Set(
    skills.value.map((item) => String(item.latestVersionId)),
  );
  const resolved = new Set(resolvedSkillBindingIds.value);
  return formData.value.skillVersionIds.filter((id) => {
    const value = String(id);
    if (candidateIds.has(value) || !resolved.has(value)) {
      return false;
    }
    const info = skillBindInfos.value[value];
    return !info || info.deleted || info.skillStatus === '1';
  });
});
const invalidSubAgentIds = computed(() =>
  optionsReady.value
    ? formData.value.subAgentIds.filter(
        (id) =>
          !subAgents.value.some((item) => String(item.agentId) === String(id)),
      )
    : [],
);
const invalidReferenceCount = computed(
  () =>
    invalidMcpIds.value.length +
    invalidSkillVersionIds.value.length +
    invalidSubAgentIds.value.length,
);

/** 一键移除失效引用：只清理已删除/已停用/不存在项，不误清可升级的旧版本绑定 */
function clearInvalidReferences() {
  const validMcp = new Set(mcpServers.value.map((item) => String(item.id)));
  const invalidSkill = new Set(
    invalidSkillVersionIds.value.map((id) => String(id)),
  );
  const validSubAgent = new Set(
    subAgents.value.map((item) => String(item.agentId)),
  );
  formData.value.mcpServerIds = formData.value.mcpServerIds.filter((id) =>
    validMcp.has(String(id)),
  );
  formData.value.skillVersionIds = formData.value.skillVersionIds.filter(
    (id) => !invalidSkill.has(String(id)),
  );
  formData.value.subAgentIds = formData.value.subAgentIds.filter((id) =>
    validSubAgent.has(String(id)),
  );
}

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

/** 对话模型同样保留不可用占位：已停用模型不能只显示裸 key，否则用户以为还能用 */
const modelOptions = computed(() => {
  const options = [...chatModelList.value];
  const key = formData.value.modelKey;
  if (key && !options.some((item) => item.value === key)) {
    options.push({
      label: t('pages.ai.agent.modelUnavailable', { key }),
      value: key,
    });
  }
  return options;
});

/** 提示词同理：已删除的提示词要在下拉里显性提示，而不是等发布体检 */
const promptOptions = computed(() => {
  const options = [...promptList.value];
  const key = formData.value.promptKey;
  if (key && !options.some((item) => item.value === key)) {
    options.push({
      label: t('pages.ai.agent.promptUnavailable', { key }),
      value: key,
    });
  }
  return options;
});

/**
 * 平台槽位是"平台内部指令"，与智能体提示词物理分离：不进入选择器（PRD-12 §12）。
 * 单独成函数，供弹窗打开与内联新建后复用同一口径。
 */
function applyPromptRows(
  rows: { isSlot?: boolean; name: string; promptKey: string }[],
): void {
  promptList.value = rows
    .filter((item) => !item.isSlot)
    .map((item) => ({
      label: `${item.name}（${item.promptKey}）`,
      value: item.promptKey,
    }));
}

const topPMin = computed(
  () => (schemaProperty('parameters', 'topP')?.exclusiveMinimum ?? 0) + 0.01,
);

/** 上下文预算说明与校验共用同一份 Schema 区间，避免文案写死后与校验漂移 */
const maxContextExtra = computed(() =>
  t('pages.ai.agent.maxContextCharsExtra', {
    min: schemaLimit(['orchestration'], 'maxContextChars', 'minimum', 1000),
    max: schemaLimit(
      ['orchestration'],
      'maxContextChars',
      'maximum',
      1_000_000,
    ),
  }),
);

/** 背景图只接受可访问地址，避免把随机文本存进发布快照 */
const backgroundPreview = computed(() => {
  const value = formData.value.backgroundImg.trim();
  return /^(https?:\/\/|\/)/i.test(value) ? value : '';
});

/** 关闭知识召回后严格无命中失去意义，联动清零避免保存出矛盾配置 */
function handleRecallChange(checked: boolean) {
  if (!checked) {
    formData.value.strictNoHit = false;
  }
}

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

/** 会话工作模式：与后端 AiChatModes 对齐，ask 会硬过滤写类工具 */
const chatModeOptions = [
  { label: t('pages.ai.agent.chatModeDefault'), value: 'default' },
  { label: t('pages.ai.agent.chatModePlan'), value: 'plan' },
  { label: t('pages.ai.agent.chatModeAsk'), value: 'ask' },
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
    {
      // 唯一性在失焦时就给出结论，避免填完整张表单才被后端拒绝；
      // 列表接口不可用（无 list 权限 / 网络失败）时放行，由后端保存时唯一约束兜底
      validator: async (_rule: unknown, value: string) => {
        if (isUpdate.value || !value) {
          return;
        }
        try {
          const result = await aiAgentList({
            agentKey: value,
            pageNum: 1,
            pageSize: 1,
          });
          if ((result?.rows ?? []).some((row) => row.agentKey === value)) {
            throw new Error(t('pages.ai.agent.agentKeyExists'));
          }
        } catch (error) {
          if (
            error instanceof Error &&
            error.message === t('pages.ai.agent.agentKeyExists')
          ) {
            throw error;
          }
        }
      },
      trigger: 'blur',
    },
  ],
  backgroundImg: [
    {
      validator: async (_rule: unknown, value: string) => {
        const url = (value ?? '').trim();
        if (url && !/^(https?:\/\/|\/)/i.test(url)) {
          throw new Error(t('pages.ai.agent.backgroundImgInvalid'));
        }
      },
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
  subAgentIds: [
    {
      validator: async (_rule, value: ID[]) => {
        // 分层编排必须有可编排对象，否则保存出的配置运行期无从下手
        if (
          formData.value.mode === 'hierarchical' &&
          (value?.length ?? 0) === 0
        ) {
          throw new Error(t('pages.ai.agent.subAgentRequired'));
        }
        const maxItems = schemaLimit(
          ['orchestration'],
          'subAgentIds',
          'maxItems',
          20,
        );
        if ((value?.length ?? 0) > maxItems) {
          throw new Error(
            t('pages.ai.agent.subAgentMaxItems', { count: maxItems }),
          );
        }
        const selfId = isUpdate.value ? currentAgentId.value : undefined;
        if (
          selfId !== undefined &&
          (value ?? []).some((id) => String(id) === String(selfId))
        ) {
          throw new Error(t('pages.ai.agent.subAgentSelfForbidden'));
        }
      },
    },
  ],
  skillVersionIds: [
    {
      validator: async (_rule, value: ID[]) => {
        const maxItems = schemaLimit(
          ['skills'],
          'skillVersionIds',
          'maxItems',
          50,
        );
        if ((value?.length ?? 0) > maxItems) {
          throw new Error(
            t('pages.ai.agent.skillMaxItems', { count: maxItems }),
          );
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
  // 重开弹窗时先作废上一次的就绪标记，避免加载期间把正常引用误判为失效
  optionsReady.value = false;
  skillGrantReady.value = false;
  skills.value = [];
  skillBindInfos.value = {};
  resolvedSkillBindingIds.value = [];
  const [
    models,
    prompts,
    tools,
    mcpServersResult,
    skillsResult,
    agentsResult,
    schema,
  ] = await Promise.allSettled([
    aiModelList({ pageSize: 200, status: '0' }),
    aiPromptList({ isSlot: false, pageSize: 200 }),
    getAiToolList(),
    aiMcpServerList({ pageSize: 200, status: '0' }),
    // 技能列表已改为真分页：编排需要全量启用态技能，显式放大页大小
    aiSkillList({ pageSize: 200, status: '0' }),
    aiAgentList({ pageSize: 500, status: '0' }),
    aiAgentConfigSchema(),
  ]);
  if (schema.status === 'fulfilled') {
    configSchema.value = schema.value;
  }
  if (models.status === 'fulfilled') {
    const rows = models.value?.rows ?? [];
    // 智能体只能用 Chat 类型模型，先在前端收口，避免发布体检才被阻断
    chatModelList.value = rows
      .filter((item) => !item.modelType || item.modelType === 'Chat')
      .map((item) => ({
        label: `${item.displayName}（${item.modelKey}）`,
        value: item.modelKey,
      }));
    rerankModelOptions.value = rows
      .filter((item) => item.modelType === 'Rerank')
      .map((item) => ({
        label: `${item.displayName}（${item.modelKey}）`,
        value: item.modelKey,
      }));
  }
  if (prompts.status === 'fulfilled') {
    applyPromptRows(prompts.value?.rows ?? []);
  }
  if (tools.status === 'fulfilled') {
    const items = tools.value?.items ?? [];
    skillTools.value = items.map((item) => ({
      name: item.name,
      displayName: item.displayName ?? '',
      description: item.description ?? '',
      toolKey: item.toolKey ?? '',
      requiresGrant: item.requiresGrant === true,
      granted: item.requiresGrant !== true || (item.roleIds?.length ?? 0) > 0,
    }));
    // 记录已授权工具键（roleIds 非空），供技能选项标注"未授权"
    grantedSkillToolKeys.value = new Set(
      items
        .filter((item) => (item.roleIds?.length ?? 0) > 0)
        .map((item) => item.toolKey),
    );
    skillGrantReady.value = true;
  }
  if (mcpServersResult.status === 'fulfilled') {
    mcpServers.value = mcpServersResult.value?.rows ?? [];
  }
  if (skillsResult.status === 'fulfilled') {
    // 技能列表已改为真分页（PageResult），这里取启用态技能资产供编排选择
    skills.value = skillsResult.value?.rows ?? [];
  }
  if (agentsResult.status === 'fulfilled') {
    // 只有已发布版本（或本身就是内置资产）才能作为子智能体被引用
    subAgents.value = (agentsResult.value?.rows ?? [])
      .filter((item) => item.isBuiltIn || item.publishedVersionId)
      .map((item) => ({ agentId: item.id, name: item.name }));
  }
  if (
    [
      models,
      prompts,
      tools,
      mcpServersResult,
      skillsResult,
      agentsResult,
      schema,
    ].some((result) => result.status === 'rejected')
  ) {
    window.message.warning(t('pages.ai.agent.optionsLoadFailed'));
  }
  optionsReady.value = true;
}

/** 快照/草稿 JSON → 扁平表单（缺字段回退默认值，避免历史配置缺键导致整表空白）
 *  refs 以关系表回填值为准：快照 JSON 不保存知识/MCP/子智能体/技能版本 ID。
 */
function applyConfig(
  json: string | undefined,
  knowledgeIds?: ID[],
  mcpServerIds?: string[],
  subAgentIds?: ID[],
  skillVersionIds?: ID[],
) {
  const defaults = getDefaultValues();
  const parentFields = {
    agentKey: formData.value.agentKey,
    name: formData.value.name,
    description: formData.value.description,
    // 图标是资产级字段（不随版本快照），应用快照时必须原样保留
    icon: formData.value.icon,
    status: formData.value.status,
    visibleDomains: formData.value.visibleDomains,
  };
  const relationFields = {
    knowledgeIds: (knowledgeIds ?? formData.value.knowledgeIds).map((id) =>
      String(id),
    ),
    mcpServerIds: mcpServerIds ?? formData.value.mcpServerIds,
    subAgentIds: (subAgentIds ?? formData.value.subAgentIds).map((id) =>
      String(id),
    ),
    skillVersionIds: (skillVersionIds ?? formData.value.skillVersionIds).map(
      (id) => String(id),
    ),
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
    knowledgeIds: (knowledgeIds ?? config.knowledge?.ids ?? []).map((id) =>
      String(id),
    ),
    mcpServerIds: mcpServerIds ?? config.skills?.mcpServerIds ?? [],
    subAgentIds: (subAgentIds ?? []).map((id) => String(id)),
    skillVersionIds: (skillVersionIds ?? []).map((id) => String(id)),
    recallEnabled: config.knowledge?.recallEnabled ?? defaults.recallEnabled,
    strictNoHit: config.knowledge?.strictNoHit ?? defaults.strictNoHit,
    rerankModelKey: config.knowledge?.rerankModelKey ?? '',
    topK: config.knowledge?.topK ?? defaults.topK,
    threshold: config.knowledge?.threshold ?? defaults.threshold,
    noHitReply: config.knowledge?.noHitReply ?? '',
    toolNames: config.skills?.toolNames ?? [],
    mode: config.mode ?? 'single',
    maxMessages: config.orchestration?.maxMessages ?? defaults.maxMessages,
    maxContextChars:
      config.orchestration?.maxContextChars ?? defaults.maxContextChars,
    maxReferenceDepth:
      config.orchestration?.maxReferenceDepth ?? defaults.maxReferenceDepth,
    openScript: config.basic?.openScript ?? '',
    backgroundImg: config.basic?.backgroundImg ?? '',
    chatMode: config.basic?.chatMode ?? defaults.chatMode,
    openQuestions: config.basic?.openQuestions ?? [],
    commands: config.basic?.commands ?? [],
    questionRecommendEnabled: config.basic?.questionRecommend?.enabled ?? true,
    questionRecommendPrompt: config.basic?.questionRecommend?.prompt ?? '',
    memoryEnabled: config.basic?.memory?.enabled ?? true,
    allowModelOverride:
      config.governance?.allowModelOverride ?? defaults.allowModelOverride,
  };
}

// 提示词版本只对当前标识有效，切换提示词后由发布时重新解析。
function resetPromptVersion() {
  formData.value.promptVersion = null;
}

/** 扁平表单 → 后端 AiAgentDraftConfig（编排模式 single / hierarchical 均原样提交） */
function buildConfig(): AiAgentDraftConfig {
  const data = formData.value;
  return {
    mode: data.mode || 'single',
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
      ids: data.knowledgeIds.map((id) => String(id)),
    },
    skills: {
      toolNames: data.toolNames,
      mcpServerIds: data.mcpServerIds,
      skillVersionIds: data.skillVersionIds.map((id) => String(id)),
    },
    orchestration: {
      maxMessages: data.maxMessages,
      maxContextChars: data.maxContextChars,
      maxReferenceDepth: data.maxReferenceDepth,
      subAgentIds: data.subAgentIds.map((id) => String(id)),
    },
    basic: {
      openScript: data.openScript.trim() || null,
      backgroundImg: data.backgroundImg.trim() || null,
      chatMode: data.chatMode,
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
    governance: {
      allowModelOverride: data.allowModelOverride,
    },
  };
}

const [BasicModal, modalApi] = useVbenModal({
  /** 隐藏弹窗内容区滚动条：技能列表在固定高度容器内独立滚动，小屏仍可滚轮浏览 */
  contentClass:
    'overflow-y-auto [scrollbar-width:none] [&::-webkit-scrollbar]:hidden',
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
    validationError.value = '';
    modalApi.modalLoading(true);
    try {
      const { agentId } = modalApi.getData() as { agentId?: ID };
      activeTab.value = 'basic';
      skillSubTab.value = 'tools';
      toolKeyword.value = '';
      skillKeyword.value = '';
      mcpKeyword.value = '';
      currentAgentId.value = agentId;
      isBuiltIn.value = false;
      isUpdate.value = false;
      agentVersionId.value = undefined;
      draftVersion.value = undefined;
      assetVersion.value = undefined;
      // 先复位再加载：详情请求失败时绝不能把上一个实体的配置留在表单里
      formData.value = getDefaultValues();
      await loadOptions();

      if (agentId) {
        isUpdate.value = true;
        const agent = await aiAgentInfo(agentId);
        isBuiltIn.value = agent?.isBuiltIn ?? false;
        assetVersion.value = agent?.version ?? undefined;
        formData.value = {
          ...getDefaultValues(),
          agentKey: agent?.agentKey ?? '',
          icon: agent?.icon ?? '',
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
            draft?.subAgentIds,
            draft?.skillVersionIds,
          );
          await resolveSkillBindings();
        } else if (agent?.publishedVersionId) {
          // 无草稿（首次发布后/内置资产）：以已发布快照为初始值，保存时由后端新建下一版草稿
          const published = await aiAgentVersionInfo(agent.publishedVersionId);
          applyConfig(
            published?.configJson,
            published?.knowledgeIds,
            published?.mcpServerIds,
            published?.subAgentIds,
            published?.skillVersionIds,
          );
          await resolveSkillBindings();
          // 快照里的版本号是发布时钉住的旧值；作为新草稿起点时清空，避免用户在不知情下钉住旧提示词
          formData.value.promptVersion = null;
        }
      }
      markPristine();
    } catch (error) {
      // 详情加载失败：复位并关窗，避免停留在一张空白/过期的表单上被误保存
      console.error(error);
      formData.value = getDefaultValues();
      isUpdate.value = false;
      markPristine();
      await modalApi.close();
    } finally {
      loading.value = false;
      modalApi.modalLoading(false);
    }
    return null;
  },
});

/**
 * 内联新建提示词：新建智能体时往往还没有可用提示词（默认部署只有内置助手那一条），
 * 先离开弹窗去提示词中心会丢掉整页编辑，所以在这里就地创建并选中。
 */
const [PromptModalComponent, promptModalApi] = useVbenModal({
  connectedComponent: PromptModal,
});

/** 草稿试聊抽屉：只在存在草稿版本后可用（PRD-24 P2） */
const [PreviewDialog, previewApi] = useVbenModal({
  connectedComponent: AgentPreviewDialog,
});

function openPreviewChat() {
  const versionId = agentVersionId.value;
  if (versionId === undefined || versionId === null || versionId === '') {
    window.message.warning(t('pages.ai.agent.previewNeedSave'));
    return;
  }
  // 面板内没有选中的真实智能体，基础交互配置直接用当前表单值快照
  const data = formData.value;
  const previewAgentBasic: AiAgentBasicConfig = {
    backgroundImg: data.backgroundImg.trim() || null,
    chatMode: data.chatMode,
    commands: [...data.commands],
    openQuestions: [...data.openQuestions],
    openScript: data.openScript.trim() || null,
    questionRecommend: {
      enabled: data.questionRecommendEnabled,
      prompt: data.questionRecommendPrompt.trim() || null,
    },
  };
  previewApi.setData({ agentVersionId: versionId, previewAgentBasic });
  previewApi.open();
}

function openPromptCreate() {
  promptModalApi.setData({});
  promptModalApi.open();
}

async function handlePromptCreated(promptKey?: string) {
  try {
    const result = await aiPromptList({ isSlot: false, pageSize: 200 });
    applyPromptRows(result?.rows ?? []);
  } catch (error) {
    console.error(error);
    window.message.warning(t('pages.ai.agent.optionsLoadFailed'));
    return;
  }
  if (promptKey) {
    formData.value.promptKey = promptKey;
    resetPromptVersion();
  }
}

/** 保存结果只带版本主键与版本号，资产/草稿乐观锁版本需重新拉取 */
async function refreshLockState(agentId: ID) {
  const agent = await aiAgentInfo(agentId);
  assetVersion.value = agent?.version ?? undefined;
  if (agentVersionId.value) {
    const draft = await aiAgentVersionInfo(agentVersionId.value);
    draftVersion.value = draft?.version ?? undefined;
  }
}

/** 新增成功后的发布引导：草稿对助手端不可见，必须显式提示下一步 */
function askPublishAfterCreate(agentId: ID) {
  window.modal.confirm({
    title: t('pages.ai.agent.publishAfterSaveTitle'),
    content: t('pages.ai.agent.publishAfterSaveContent'),
    okText: t('pages.ai.agent.publishNow'),
    cancelText: t('pages.ai.agent.publishLater'),
    onOk: () => emit('publish', agentId),
  });
}

async function handleConfirm() {
  validationError.value = '';
  const instance = formInstance.value;
  if (!instance) {
    // 加载中表单尚未挂载，不能跳过校验直接提交默认值
    window.message.warning(t('pages.ai.agent.formNotReady'));
    return;
  }
  try {
    await instance.validate();
  } catch (error) {
    // 校验失败只切换 Tab，不再走保存分支（避免锁定按钮与重复提示）
    focusFirstError(error);
    return;
  }
  let createdAgentId: ID | undefined;
  try {
    saving.value = true;
    modalApi.lock(true);
    const data = formData.value;
    const base = {
      agentKey: data.agentKey.trim(),
      icon: data.icon.trim(),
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
      createdAgentId = result?.agentId;
    }
    emit('reload');
    markPristine();
    await modalApi.close();
    if (createdAgentId) {
      askPublishAfterCreate(createdAgentId);
    }
  } catch (error) {
    // 失败提示由 @mud/core 的响应处理统一弹出，这里只负责复位按钮与弹窗状态；
    // 乐观锁冲突（601）额外给出明确引导：编辑内容保留，刷新后重试即可
    console.error(error);
    if (error instanceof BusinessException && error.code === 601) {
      validationError.value = t('pages.ai.agent.saveConflictTip');
      void nextTick(() =>
        formBodyRef.value?.scrollIntoView({
          behavior: 'smooth',
          block: 'start',
        }),
      );
    }
  } finally {
    saving.value = false;
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title" width="min(960px, 94vw)">
    <div v-if="loading" class="text-muted-foreground py-6 text-center text-sm">
      {{ $t('pages.ai.agent.loading') }}
    </div>
    <Form
      v-else
      ref="formInstance"
      :label-col="MODAL_LABEL_COL"
      :model="formData"
    >
      <div
        v-if="isBuiltIn"
        class="text-muted-foreground mb-3 rounded-md border border-dashed px-3 py-2 text-xs"
      >
        {{ $t('pages.ai.agent.builtInTip') }}
      </div>
      <div
        v-if="validationError"
        class="border-destructive/40 text-destructive mb-3 rounded-md border border-dashed px-3 py-2 text-xs"
      >
        {{ validationError }}
      </div>
      <div ref="formBodyRef" class="agent-draft-form">
        <Tabs v-model:active-key="activeTab" size="small">
          <TabPane
            key="basic"
            :tab="$t('pages.ai.agent.tabBasic')"
            force-render
          >
            <div
              class="bg-muted/40 text-muted-foreground mb-4 rounded-md px-3 py-2 text-xs"
            >
              {{ $t('pages.ai.agent.assetFieldsHint') }}
            </div>
            <Row :gutter="16">
              <Col :span="12">
                <FormItem
                  :label="$t('pages.ai.agent.agentKey')"
                  name="agentKey"
                  :rules="formRules.agentKey"
                  :tooltip="
                    isUpdate ? $t('pages.ai.agent.agentKeyExtra') : undefined
                  "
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
                  :label="$t('pages.ai.agent.icon')"
                  name="icon"
                  :tooltip="$t('pages.ai.agent.iconExtra')"
                >
                  <IconPicker
                    v-model="formData.icon"
                    :placeholder="$t('pages.ai.agent.iconPlaceholder')"
                  />
                </FormItem>
              </Col>
              <Col :span="12">
                <FormItem
                  :label="$t('pages.common.status')"
                  name="status"
                  :tooltip="$t('pages.ai.agent.statusExtra')"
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
            </Row>
            <FormItem
              :label="$t('pages.ai.agent.visibleDomains')"
              name="visibleDomains"
              :rules="formRules.visibleDomains"
              :tooltip="$t('pages.ai.agent.visibleDomainsExtra')"
            >
              <FormSelect
                v-model:value="formData.visibleDomains"
                mode="multiple"
                :options="domainOptions"
                :placeholder="$t('pages.ai.agent.visibleDomainsPlaceholder')"
              />
            </FormItem>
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
              <Col :span="24">
                <FormItem
                  :label="$t('pages.ai.agent.model')"
                  name="modelKey"
                  :rules="formRules.modelKey"
                  :tooltip="$t('pages.ai.agent.modelExtra')"
                >
                  <ModelSelect
                    v-model:value="formData.modelKey"
                    purpose="Chat"
                    source="system"
                    :options="modelOptions"
                    allow-clear
                    :placeholder="$t('pages.ai.agent.modelPlaceholder')"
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
                  :tooltip="$t('pages.ai.agent.promptExtra')"
                >
                  <div class="flex w-full items-center gap-2">
                    <FormSelect
                      v-model:value="formData.promptKey"
                      class="min-w-0 flex-1"
                      :options="promptOptions"
                      allow-clear
                      :placeholder="$t('pages.ai.agent.promptPlaceholder')"
                      show-search
                      @change="resetPromptVersion"
                    />
                    <a-button size="small" @click="openPromptCreate">
                      {{ $t('pages.ai.agent.newPrompt') }}
                    </a-button>
                  </div>
                </FormItem>
              </Col>
              <Col :span="12">
                <FormItem
                  :label="$t('pages.ai.agent.promptVersion')"
                  name="promptVersion"
                  :rules="numericRules.promptVersion"
                  :tooltip="$t('pages.ai.agent.promptVersionExtra')"
                >
                  <FormInputNumber
                    v-model:value="formData.promptVersion"
                    style="width: 100%"
                    :max="
                      schemaLimit(
                        ['prompt'],
                        'version',
                        'maximum',
                        2_147_483_647,
                      )
                    "
                    :min="schemaLimit(['prompt'], 'version', 'minimum', 1)"
                    :placeholder="$t('pages.ai.agent.promptVersionPlaceholder')"
                  />
                </FormItem>
              </Col>
            </Row>
            <Collapse
              v-model:active-key="runtimeAdvancedOpen"
              ghost
              size="small"
            >
              <CollapsePanel
                key="sampling"
                :header="$t('pages.ai.agent.advancedParams')"
              >
                <div
                  class="bg-muted/40 text-muted-foreground mb-3 rounded-md px-3 py-2 text-xs"
                >
                  {{ $t('pages.ai.agent.samplingHint') }}
                </div>
                <Row :gutter="16">
                  <Col :span="12">
                    <FormItem
                      :label="$t('pages.ai.agent.temperature')"
                      name="temperature"
                      :rules="numericRules.temperature"
                    >
                      <FormInputNumber
                        v-model:value="formData.temperature"
                        style="width: 100%"
                        :max="
                          schemaLimit(
                            ['parameters'],
                            'temperature',
                            'maximum',
                            2,
                          )
                        "
                        :min="
                          schemaLimit(
                            ['parameters'],
                            'temperature',
                            'minimum',
                            0,
                          )
                        "
                        :step="0.1"
                      />
                    </FormItem>
                  </Col>
                  <Col :span="12">
                    <FormItem
                      :label="$t('pages.ai.agent.topP')"
                      name="topP"
                      :rules="numericRules.topP"
                    >
                      <FormInputNumber
                        v-model:value="formData.topP"
                        style="width: 100%"
                        :max="schemaLimit(['parameters'], 'topP', 'maximum', 1)"
                        :min="topPMin"
                        :step="0.05"
                      />
                    </FormItem>
                  </Col>
                </Row>
                <Row :gutter="16">
                  <Col :span="12">
                    <FormItem
                      :label="$t('pages.ai.agent.maxOutputTokens')"
                      name="maxOutputTokens"
                      :rules="numericRules.maxOutputTokens"
                    >
                      <FormInputNumber
                        v-model:value="formData.maxOutputTokens"
                        style="width: 100%"
                        :max="
                          schemaLimit(
                            ['parameters'],
                            'maxOutputTokens',
                            'maximum',
                            1_000_000,
                          )
                        "
                        :min="
                          schemaLimit(
                            ['parameters'],
                            'maxOutputTokens',
                            'minimum',
                            1,
                          )
                        "
                      />
                    </FormItem>
                  </Col>
                  <Col :span="12">
                    <FormItem
                      :label="$t('pages.ai.agent.reasoningEffortLabel')"
                      name="reasoningEffort"
                      :tooltip="$t('pages.ai.agent.reasoningEffortExtra')"
                    >
                      <FormSelect
                        v-model:value="formData.reasoningEffort"
                        :options="reasoningEffortOptions"
                        allow-clear
                        :placeholder="
                          $t('pages.ai.agent.reasoningEffortPlaceholder')
                        "
                      />
                    </FormItem>
                  </Col>
                </Row>
                <Row :gutter="16">
                  <Col :span="12">
                    <FormItem
                      :label="$t('pages.ai.agent.reasoningOutputLabel')"
                      name="reasoningOutput"
                      :tooltip="$t('pages.ai.agent.reasoningOutputExtra')"
                    >
                      <FormSelect
                        v-model:value="formData.reasoningOutput"
                        :options="reasoningOutputOptions"
                        allow-clear
                        :placeholder="
                          $t('pages.ai.agent.reasoningOutputPlaceholder')
                        "
                      />
                    </FormItem>
                  </Col>
                </Row>
              </CollapsePanel>
            </Collapse>
          </TabPane>

          <TabPane
            key="knowledge"
            :tab="$t('pages.ai.agent.tabKnowledge')"
            force-render
          >
            <FormItem
              :label="$t('pages.ai.agent.knowledgeIds')"
              name="knowledgeIds"
              :tooltip="$t('pages.ai.agent.knowledgeExtra')"
            >
              <SelectorField
                :columns="knowledgeSelectorColumns(t)"
                default-status="0"
                mode="multiple"
                :max-select="schemaLimit(['knowledge'], 'ids', 'maxItems', 100)"
                :model-value="knowledgeKeys"
                :placeholder="$t('pages.ai.agent.knowledgePlaceholder')"
                :source="knowledgeSource"
                :status-options="knowledgeStatusOptions(t)"
                :title="$t('pages.ai.agent.knowledgeIds')"
                @update:model-value="setKnowledgeIds"
              />
            </FormItem>
            <Row :gutter="16">
              <Col :span="12">
                <FormItem
                  :label="$t('pages.ai.agent.recallEnabled')"
                  name="recallEnabled"
                  :tooltip="$t('pages.ai.agent.recallEnabledExtra')"
                >
                  <Switch
                    v-model:checked="formData.recallEnabled"
                    @change="handleRecallChange"
                  />
                </FormItem>
              </Col>
              <Col :span="12">
                <FormItem
                  :label="$t('pages.ai.agent.strictNoHit')"
                  name="strictNoHit"
                  :tooltip="$t('pages.ai.agent.strictNoHitExtra')"
                >
                  <Switch
                    v-model:checked="formData.strictNoHit"
                    :disabled="!formData.recallEnabled"
                  />
                </FormItem>
              </Col>
            </Row>
            <Row :gutter="16">
              <Col :span="24">
                <FormItem
                  :label="$t('pages.ai.agent.rerankModel')"
                  name="rerankModelKey"
                  :tooltip="$t('pages.ai.agent.rerankModelExtra')"
                >
                  <ModelSelect
                    v-model:value="formData.rerankModelKey"
                    purpose="Rerank"
                    source="system"
                    :options="rerankOptions"
                    :disabled="!formData.recallEnabled"
                    allow-clear
                    :placeholder="$t('pages.ai.agent.rerankPlaceholder')"
                  />
                </FormItem>
              </Col>
            </Row>
            <Row :gutter="16">
              <Col :span="12">
                <FormItem
                  :label="$t('pages.ai.agent.topK')"
                  name="topK"
                  :rules="numericRules.topK"
                >
                  <FormInputNumber
                    v-model:value="formData.topK"
                    style="width: 100%"
                    :disabled="!formData.recallEnabled"
                    :max="schemaLimit(['knowledge'], 'topK', 'maximum', 50)"
                    :min="schemaLimit(['knowledge'], 'topK', 'minimum', 1)"
                  />
                </FormItem>
              </Col>
              <Col :span="12">
                <FormItem
                  :label="$t('pages.ai.agent.threshold')"
                  name="threshold"
                  :rules="numericRules.threshold"
                >
                  <FormInputNumber
                    v-model:value="formData.threshold"
                    style="width: 100%"
                    :disabled="!formData.recallEnabled"
                    :max="schemaLimit(['knowledge'], 'threshold', 'maximum', 1)"
                    :min="schemaLimit(['knowledge'], 'threshold', 'minimum', 0)"
                    :step="0.05"
                  />
                </FormItem>
              </Col>
            </Row>
            <FormItem
              :label="$t('pages.ai.agent.noHitReply')"
              name="noHitReply"
            >
              <TextArea
                v-model:value="formData.noHitReply"
                :disabled="!formData.recallEnabled"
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
            <div class="mb-3 flex justify-center">
              <Segmented
                v-model:value="skillSubTab"
                :options="skillSubTabOptions"
              />
            </div>
            <div v-show="skillSubTab === 'tools'">
              <div class="text-muted-foreground mb-2 text-xs leading-5">
                {{ $t('pages.ai.agent.toolNamesExtra') }}
              </div>
              <FormItem
                class="agent-skill-field !mb-0"
                name="toolNames"
                :rules="formRules.toolNames"
              >
                <AgentSkillPicker
                  v-model="formData.toolNames"
                  v-model:keyword="toolKeyword"
                  :cards="filteredToolCards"
                  :max="toolMax"
                />
                <div
                  v-if="
                    formData.chatMode === 'ask' && formData.toolNames.length > 0
                  "
                  class="text-muted-foreground mt-1 text-xs"
                >
                  {{ $t('pages.ai.agent.askToolFilterTip') }}
                </div>
              </FormItem>
            </div>
            <div v-show="skillSubTab === 'skills'">
              <div class="text-muted-foreground mb-2 text-xs leading-5">
                {{ $t('pages.ai.agent.skillsExtra') }}
              </div>
              <FormItem
                class="agent-skill-field !mb-0"
                name="skillVersionIds"
                :rules="formRules.skillVersionIds"
              >
                <AgentSkillPicker
                  v-model="skillKeys"
                  v-model:keyword="skillKeyword"
                  :cards="filteredSkillCards"
                  :max="skillMax"
                  @upgrade="upgradeSkill"
                />
              </FormItem>
            </div>
            <div v-show="skillSubTab === 'mcp'">
              <div class="text-muted-foreground mb-2 text-xs leading-5">
                {{ $t('pages.ai.agent.mcpServersExtra') }}
              </div>
              <FormItem
                class="agent-skill-field !mb-0"
                name="mcpServerIds"
                :rules="formRules.mcpServerIds"
              >
                <AgentSkillPicker
                  v-model="formData.mcpServerIds"
                  v-model:keyword="mcpKeyword"
                  :cards="filteredMcpCards"
                  :max="mcpMax"
                />
              </FormItem>
            </div>
            <Alert
              v-if="invalidReferenceCount > 0"
              class="!mt-3 !mb-0"
              type="warning"
              show-icon
            >
              <template #description>
                <div class="flex flex-wrap items-center gap-2">
                  <span>
                    {{
                      $t('pages.ai.agent.invalidReferencesTip', {
                        count: invalidReferenceCount,
                        mcp: invalidMcpIds.length,
                        skill: invalidSkillVersionIds.length,
                        agent: invalidSubAgentIds.length,
                      })
                    }}
                  </span>
                  <a-button
                    size="small"
                    type="link"
                    @click="clearInvalidReferences"
                  >
                    {{ $t('pages.ai.agent.clearInvalidReferences') }}
                  </a-button>
                </div>
              </template>
            </Alert>
            <div class="mt-4 border-t pt-4">
              <div class="agent-section-title">
                {{ $t('pages.ai.agent.groupOrchestration') }}
              </div>
              <Row :gutter="16">
                <Col :span="12">
                  <FormItem
                    :label="$t('pages.ai.agent.mode')"
                    name="mode"
                    :tooltip="$t('pages.ai.agent.modeExtra')"
                  >
                    <FormSelect
                      v-model:value="formData.mode"
                      :options="[
                        {
                          label: t('pages.ai.agent.modeSingle'),
                          value: 'single',
                        },
                        {
                          label: t('pages.ai.agent.modeHierarchical'),
                          value: 'hierarchical',
                        },
                      ]"
                    />
                  </FormItem>
                </Col>
                <Col v-if="formData.mode === 'hierarchical'" :span="12">
                  <FormItem
                    :label="$t('pages.ai.agent.maxReferenceDepth')"
                    name="maxReferenceDepth"
                    :rules="numericRules.maxReferenceDepth"
                    :tooltip="$t('pages.ai.agent.maxReferenceDepthExtra')"
                  >
                    <FormInputNumber
                      v-model:value="formData.maxReferenceDepth"
                      style="width: 100%"
                      :max="
                        schemaLimit(
                          ['orchestration'],
                          'maxReferenceDepth',
                          'maximum',
                          8,
                        )
                      "
                      :min="
                        schemaLimit(
                          ['orchestration'],
                          'maxReferenceDepth',
                          'minimum',
                          1,
                        )
                      "
                      :precision="0"
                    />
                  </FormItem>
                </Col>
              </Row>
              <FormItem
                :label="$t('pages.ai.agent.subAgents')"
                name="subAgentIds"
                :rules="formRules.subAgentIds"
                :tooltip="$t('pages.ai.agent.subAgentsExtra')"
              >
                <FormSelect
                  v-model:value="formData.subAgentIds"
                  mode="multiple"
                  :max-count="
                    schemaLimit(
                      ['orchestration'],
                      'subAgentIds',
                      'maxItems',
                      20,
                    )
                  "
                  :options="subAgentOptions"
                  allow-clear
                  :placeholder="$t('pages.ai.agent.subAgentsPlaceholder')"
                  show-search
                />
              </FormItem>
              <Collapse
                v-model:active-key="orchestrationAdvancedOpen"
                ghost
                size="small"
              >
                <CollapsePanel
                  key="budget"
                  :header="$t('pages.ai.agent.advancedOptions')"
                >
                  <Row :gutter="16">
                    <Col :span="12">
                      <FormItem
                        :label="$t('pages.ai.agent.maxMessages')"
                        name="maxMessages"
                        :rules="numericRules.maxMessages"
                      >
                        <FormInputNumber
                          v-model:value="formData.maxMessages"
                          style="width: 100%"
                          :max="
                            schemaLimit(
                              ['orchestration'],
                              'maxMessages',
                              'maximum',
                              200,
                            )
                          "
                          :min="
                            schemaLimit(
                              ['orchestration'],
                              'maxMessages',
                              'minimum',
                              1,
                            )
                          "
                        />
                      </FormItem>
                    </Col>
                    <Col :span="12">
                      <FormItem
                        :label="$t('pages.ai.agent.maxContextChars')"
                        name="maxContextChars"
                        :rules="contextRules"
                        :tooltip="maxContextExtra"
                      >
                        <FormInputNumber
                          v-model:value="formData.maxContextChars"
                          style="width: 100%"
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
                </CollapsePanel>
              </Collapse>
            </div>
          </TabPane>

          <TabPane
            key="interaction"
            :tab="$t('pages.ai.agent.tabInteraction')"
            force-render
          >
            <div class="agent-section-title">
              {{ $t('pages.ai.agent.groupInteraction') }}
            </div>
            <FormItem
              :label="$t('pages.ai.agent.openScript')"
              name="openScript"
            >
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
              <Col :span="12">
                <FormItem
                  :label="$t('pages.ai.agent.backgroundImg')"
                  name="backgroundImg"
                  :rules="formRules.backgroundImg"
                  :tooltip="$t('pages.ai.agent.backgroundImgExtra')"
                >
                  <div class="flex items-start gap-2">
                    <FormInput
                      v-model:value="formData.backgroundImg"
                      class="flex-1"
                      allow-clear
                      :maxlength="
                        schemaLimit(
                          ['basic'],
                          'backgroundImg',
                          'maxLength',
                          500,
                        )
                      "
                      :placeholder="
                        $t('pages.ai.agent.backgroundImgPlaceholder')
                      "
                    />
                    <div
                      class="border-border bg-muted flex h-8 w-14 shrink-0 items-center justify-center overflow-hidden rounded border"
                    >
                      <img
                        v-if="backgroundPreview"
                        :src="backgroundPreview"
                        alt=""
                        class="h-full w-full object-cover"
                      />
                      <span v-else class="text-muted-foreground text-xs">
                        {{ $t('pages.ai.agent.backgroundImgPreview') }}
                      </span>
                    </div>
                  </div>
                </FormItem>
              </Col>
              <Col :span="12">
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
              :tooltip="$t('pages.ai.agent.questionRecommendPromptExtra')"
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
            <div class="mt-4 border-t pt-4">
              <div class="agent-section-title">
                {{ $t('pages.ai.agent.groupGovernance') }}
              </div>
              <FormItem
                :label="$t('pages.ai.agent.chatModeLabel')"
                name="chatMode"
                :tooltip="$t('pages.ai.agent.chatModeExtra')"
              >
                <FormSelect
                  v-model:value="formData.chatMode"
                  :options="chatModeOptions"
                />
              </FormItem>
              <FormItem
                :label="$t('pages.ai.agent.memoryLabel')"
                name="memoryEnabled"
                :tooltip="$t('pages.ai.agent.memoryExtra')"
              >
                <Switch v-model:checked="formData.memoryEnabled" />
              </FormItem>
              <FormItem
                :label="$t('pages.ai.agent.allowModelOverrideLabel')"
                name="allowModelOverride"
                :tooltip="$t('pages.ai.agent.allowModelOverrideExtra')"
              >
                <Switch v-model:checked="formData.allowModelOverride" />
              </FormItem>
            </div>
          </TabPane>
        </Tabs>
      </div>
    </Form>
    <PromptModalComponent @reload="handlePromptCreated" />
    <PreviewDialog />
    <template #footer>
      <div class="flex w-full items-center justify-between gap-3">
        <div class="flex min-w-0 items-center gap-3">
          <a-button
            :disabled="loading || !agentVersionId"
            :title="
              agentVersionId ? undefined : $t('pages.ai.agent.previewNeedSave')
            "
            @click="openPreviewChat"
          >
            {{ $t('pages.ai.agent.previewAction') }}
          </a-button>
          <span class="text-muted-foreground text-left text-xs">
            {{ $t('pages.ai.agent.draftOnlyHint') }}
          </span>
        </div>
        <div class="flex shrink-0 gap-2">
          <a-button @click="modalApi.close()">{{
            $t('pages.common.cancel')
          }}</a-button>
          <a-button
            :disabled="loading"
            :loading="saving"
            type="primary"
            @click="handleConfirm"
          >
            {{ $t('pages.ai.agent.saveDraft') }}
          </a-button>
        </div>
      </div>
    </template>
  </BasicModal>
</template>

<style scoped>
.agent-draft-form :deep(.ant-tabs-nav) {
  margin-bottom: 16px;
}

.agent-draft-form :deep(.ant-form-item) {
  margin-bottom: 16px;
}

.agent-draft-form :deep(.ant-form-item-label > label) {
  color: var(--ant-color-text-secondary);
}

.agent-skill-field :deep(.ant-form-item-label) {
  display: none;
}

.agent-skill-field :deep(.ant-form-item-control) {
  flex: 1 1 0;
  width: 100%;
  max-width: 100%;
}

.agent-section-title {
  display: flex;
  gap: 8px;
  align-items: center;
  margin-bottom: 12px;
  font-size: 12px;
  font-weight: 500;
  color: var(--ant-color-text-secondary);
}

.agent-section-title::before {
  width: 2px;
  height: 12px;
  content: '';
  background: var(--ant-color-primary);
  border-radius: 9999px;
}
</style>
