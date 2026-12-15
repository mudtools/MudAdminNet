<script setup lang="ts">
import type { ID } from '@mud/contracts';
import type {
  AiAgentBasicConfig,
  AiChatAttachment,
  AiChatCitation,
  AiMyQuotaVo,
  AiRuntimeInfo,
  AiSessionSummaryItem,
} from '@mud/contracts/ai';
import type { AiActiveSessionSnapshot } from '@mud/core/ai';

import type { AiViewContext } from './provider';
import type {
  AiConfirmOptions,
  AiDialogPlatform,
  AiDocumentSavePayload,
} from './types';

import {
  computed,
  h,
  nextTick,
  onBeforeUnmount,
  onMounted,
  provide,
  ref,
  watch,
} from 'vue';

import {
  clearActiveAiSession,
  deriveDocumentTitle,
  readActiveAiSession,
  resolveAttachmentKind,
  selectVisibleSessions,
  useAiAttachments,
  useAiChat,
  useAiSessions,
  useSentAttachmentUrls,
  writeActiveAiSession,
} from '@mud/core/ai';
import { Alert, Button, Drawer, message, Spin } from 'antdv-next';

import AgentPicker from './agent-picker.vue';
import ChatCitationModal from './components/chat-citation-modal.vue';
import ChatComposer from './components/chat-composer.vue';
import ChatHeader from './components/chat-header.vue';
import ChatMessageList from './components/chat-message-list.vue';
import ChatReadiness from './components/chat-readiness.vue';
import ChatStatusBar from './components/chat-status-bar.vue';
import ConsentDialog from './components/consent-dialog.vue';
import DocumentSaveDialog from './components/document-save-dialog.vue';
import SamplingOverridePopover from './components/sampling-override-popover.vue';
import SessionSidebar from './components/session-sidebar.vue';
import ToolActionCard from './components/tool-action-card.vue';
import { buildModelOptions } from './model-options';
import { AI_VIEW_CONTEXT } from './provider';

const props = withDefaults(
  defineProps<{
    /** 嵌入式形态（抽屉/面板内使用）：由外层控制高度，不再假设整页布局 */
    embedded?: boolean;
    /** 首屏是否先展示智能体卡片墙（多智能体时默认开启） */
    enableAgentPicker?: boolean;
    /** 外部深链指定的智能体；命中可用列表时优先选中并跳过卡片墙 */
    initialAgentId?: ID | null;
    /**
     * 外部深链预置的对话上下文：写入输入草稿，由用户确认后再发送。
     * 用于调度中心等场景携带任务/日志事实跳转进入。
     */
    initialPrompt?: null | string;
    /**
     * 库内问答：锁定单个知识库作用域。
     * 提供后忽略 `initialAgentId`（两者互斥，同传会被服务端拒绝）。
     */
    knowledgeBaseId?: ID | null;
    /** 锁定智能体切换：预览调试等场景下禁止在面板内换智能体，避免与预览作用域错配 */
    lockAgent?: boolean;
    platform: AiDialogPlatform;
    /**
     * 草稿预览时的基础交互配置（开场白/背景图/快捷指令/推荐问题）：
     * 面板未选中真实智能体，这些展示项必须由草稿配置提供，否则会回退成默认智能体的旧值。
     */
    previewAgentBasic?: AiAgentBasicConfig | null;
    /**
     * 草稿预览：非空即用该草稿版本配置试聊（不落会话/不记用量），
     * 由平台适配层把请求切到预览端点（PRD-24 P2）。
     */
    previewAgentVersionId?: ID | null;
    /** 当前库名：仅用于面板顶部标识「仅检索本库」 */
    scopeName?: string;
    /** 是否展示历史会话侧栏（库内问答面板默认不展示） */
    showSessionSidebar?: boolean;
  }>(),
  {
    embedded: false,
    enableAgentPicker: true,
    initialAgentId: null,
    knowledgeBaseId: null,
    initialPrompt: null,
    scopeName: '',
    showSessionSidebar: true,
    previewAgentVersionId: null,
    lockAgent: false,
    previewAgentBasic: null,
  },
);

provide<AiViewContext>(AI_VIEW_CONTEXT, {
  canDownloadCitation: () =>
    Boolean(props.platform.downloadCitation) &&
    (props.platform.canDownloadCitation?.() ??
      props.platform.hasPermission('ai:knowledge:read')),
  downloadCitation: props.platform.downloadCitation,
  openCitationSource: props.platform.openCitationSource,
  confirm: (options) =>
    props.platform.confirm?.(options) ??
    Promise.resolve(
      globalThis.confirm(`${options.title}\n\n${options.content}`),
    ),
});

const config = ref<AiRuntimeInfo>();
const configLoading = ref(true);
const configError = ref('');
const draft = ref('');
// 深链预置只落一次草稿，避免与用户后续输入互相覆盖
const initialPromptApplied = ref(false);
watch(
  () => props.initialPrompt,
  (value) => {
    if (initialPromptApplied.value || !value) {
      return;
    }
    initialPromptApplied.value = true;
    draft.value = value;
  },
  { immediate: true },
);
/** 窄屏历史抽屉：≥lg 时侧栏常驻，此开关不参与布局 */
const historyOpen = ref(false);
const messageListRef = ref<InstanceType<typeof ChatMessageList>>();
const citationOpen = ref(false);
const activeCitation = ref<AiChatCitation | null>(null);
/** 首屏引导态：多智能体时先展示卡片墙（单智能体直接进对话） */
const picking = ref(false);
/** 缺已发布智能体时的降级开关：点「先直接体验基础对话」后进入默认编排 */
const basicChatFallback = ref(false);

const {
  messages,
  streaming,
  sessionId,
  modelKey,
  agentId,
  knowledgeBaseId: chatKnowledgeBaseId,
  error,
  notice,
  phases,
  degradedFrom,
  activeModelKey,
  setSamplingOverride,
  effectiveParameters,
  recommendedQuestions,
  contextUsage,
  pendingAction,
  pendingActionBusy,
  loadContextUsage,
  confirmPendingAction,
  cancelPendingAction,
  send,
  stop,
  clear,
  newSession,
  setModel,
  setAgent,
  setQuestionRecommend,
  switchAgent,
  switchScope,
  switchModel,
  regenerate,
  editResend,
  openSession,
  clearNotice,
  clearError,
} = useAiChat({
  api: props.platform.api,
  streamUrl: props.platform.streamUrl,
  getAccessToken: props.platform.getAccessToken,
  getClientId: props.platform.getClientId,
  getPreviewAgentVersionId: () => props.previewAgentVersionId ?? null,
  onUnauthorized: props.platform.onUnauthorized,
});

const {
  sessions,
  loading: sessionsLoading,
  error: sessionsError,
  hasMore: sessionsHasMore,
  refresh: refreshSessions,
  loadMore: loadMoreSessions,
  remove: removeSession,
  loadTurns,
  compactions,
  loadCompactions,
  clearCompactions,
} = useAiSessions(props.platform.api);

/** 历史会话打开序号：快速连点时只认最后一次，避免旧响应覆盖新会话 */
let sessionLoadSeq = 0;

/** 切换会话/新会话/切换智能体时作废在途的历史加载 */
function invalidateSessionLoad() {
  sessionLoadSeq += 1;
  clearCompactions();
}

/** 库内问答：锁定单个知识库作用域，不允许在面板内切换智能体 */
const isScoped = computed(
  () => props.knowledgeBaseId !== null && props.knowledgeBaseId !== undefined,
);

/**
 * 是否把活跃会话定位写入本地：仅独立对话入口（有会话侧栏、非预览、非锁定面板）。
 * 库内问答面板与草稿预览共用同一组件，不能覆盖主对话页记住的会话。
 */
const persistActiveSession = computed(
  () =>
    props.showSessionSidebar &&
    !isScoped.value &&
    props.previewAgentVersionId === null &&
    !props.lockAgent,
);

/**
 * 会话定位随当前会话绑定元数据一起落本地：
 * 管理端菜单默认不缓存组件，切页会卸载本组件，回来后靠这份定位从服务端轮次恢复对话。
 */
watch(
  [sessionId, modelKey, agentId, chatKnowledgeBaseId],
  ([id, model, agent, knowledgeBase], previous) => {
    if (!persistActiveSession.value) {
      return;
    }
    if (!id) {
      // 仅在从有会话切到无会话（新会话/清空/删除/换模型）时清理；
      // 首屏空会话期间初始化智能体与模型不得清掉待恢复的本地定位
      if (previous?.[0]) {
        clearActiveAiSession();
      }
      return;
    }
    const scoped =
      knowledgeBase !== null &&
      knowledgeBase !== undefined &&
      String(knowledgeBase) !== '';
    writeActiveAiSession({
      agentId: agent,
      modelKey: model,
      savedAt: Date.now(),
      scopeId: scoped ? knowledgeBase : null,
      scopeKind: scoped ? 'knowledge' : 'agent',
      sessionId: id,
    });
  },
);

/** 侧栏只展示当前作用域的历史，避免在锁定面板里点开另一作用域的会话 */
const visibleSessions = computed(() =>
  selectVisibleSessions(
    sessions.value,
    isScoped.value ? { id: props.knowledgeBaseId, kind: 'knowledge' } : null,
  ),
);

watch(
  () => props.knowledgeBaseId,
  (value) => switchScope(value ?? null),
  { immediate: true },
);

/**
 * 草稿版本变化 = 换了一份配置：清空本地消息与会话引用重新开聊。
 * sessionId 每轮由预览端点重建，旧的本地引用不能留给下一版。
 */
watch(
  () => props.previewAgentVersionId,
  () => {
    newSession();
  },
);

/** 侧栏不展示时不刷新列表（库内问答面板无侧栏，避免每条消息多一次列表请求） */
function refreshSessionsIfVisible() {
  if (props.showSessionSidebar) {
    void refreshSessions();
  }
}

/** 窄屏打开历史抽屉时顺带刷新一次，避免看到过期列表 */
function openHistoryDrawer() {
  historyOpen.value = true;
  refreshSessionsIfVisible();
}

const {
  items: pendingAttachments,
  uploading: attachmentsUploading,
  add: addAttachment,
  retry: retryAttachment,
  remove: removeAttachment,
  clear: clearAttachments,
  toRequestAttachments,
} = useAiAttachments(props.platform.api.upload);

const consentOpen = ref(false);
const consentSaving = ref(false);
/** 等用户确认条款后再发送的内容（同意后自动续发） */
const pendingSend = ref<null | {
  attachments: AiChatAttachment[];
  text: string;
}>(null);

const enabled = computed(() => config.value?.enabled === true);
/** 附件入口：总开关 + 管理员附件开关同时打开 */
const attachmentEnabled = computed(
  () => enabled.value && config.value?.attachmentEnabled === true,
);

const canManageModels = computed(() =>
  props.platform.hasPermission('ai:model:list'),
);
/** 「有未发布改动」只对能编辑智能体的人展示：业务端/移动端看不到草稿概念 */
const canManageAgents = computed(() =>
  props.platform.hasPermission('ai:agent:edit'),
);
/**
 * 上传走 `/ai/attachment`（仅要求 ai:chat:use，与对话同权限），
 * 因此业务端不再需要文件管理权限；可达本页即可上传，服务端仍会二次校验。
 */
const canUpload = computed(() => attachmentEnabled.value);

const agentOptions = computed(() => config.value?.agents ?? []);
const selectedAgent = computed(() =>
  agentOptions.value.find(
    (item) => String(item.agentId) === String(agentId.value),
  ),
);
const selectedAgentBasic = computed(() => selectedAgent.value?.basic);

/**
 * 追问推荐开关：优先跟随草稿预览配置，其次当前选中的真实智能体；
 * 两者都缺失时不动本地状态（保持上一次值）。
 */
watch(
  [selectedAgentBasic, () => props.previewAgentBasic],
  ([basic, previewBasic]) => {
    const source = previewBasic ?? basic;
    if (source) {
      setQuestionRecommend(source.questionRecommend);
    }
  },
  { immediate: true },
);

/**
 * 一轮生成结束后刷新压缩记录：服务端可能在本轮触发被动压缩，
 * 时间线需及时出现「第 N 轮前已压缩为摘要」条目。
 */
watch(streaming, (value) => {
  if (!value && sessionId.value) {
    void loadCompactions(sessionId.value);
  }
});

/**
 * 当前智能体绑定的模型（PRD DES-01 覆盖显性化的基准线）：
 * 库内问答与默认编排（未进入智能体）返回 null，模型按用户偏好/系统默认链解析。
 */
const agentBoundModelKey = computed(
  () => selectedAgent.value?.modelKey ?? null,
);

/** 治理锁定：智能体发布快照禁止用户切换模型（快照缺失视为允许，PRD DES-04） */
const modelLocked = computed(
  () => !isScoped.value && selectedAgent.value?.allowModelOverride === false,
);

/** 模型显示名（切换确认文案用） */
function modelDisplayName(key?: null | string) {
  return (
    config.value?.models.find((item) => item.modelKey === key)?.displayName ??
    key ??
    '—'
  );
}

/**
 * 模型下拉：来源标注（PRD DES-01）——智能体绑定 > 用户偏好 > 系统默认，
 * 有智能体作用域时不再展示"（默认）"系统标注，避免三级标签认知过载。
 * 能力护栏前置（PRD DES-03）：部署存在可用工具而模型不支持时直接禁用并给原因。
 */
const toolRequired = computed(() => (config.value?.tools?.length ?? 0) > 0);
const modelOptions = computed(() =>
  buildModelOptions({
    agentBoundModelKey: agentBoundModelKey.value,
    models: config.value?.models ?? [],
    toolRequired: toolRequired.value,
    userDefaultModelKey: config.value?.userDefaultModelKey,
  }),
);

/**
 * 选中项：本地已选（会话绑定/用户切换）> 智能体绑定 > 用户上次选择 > 系统默认 > 列表首个。
 * 智能体绑定优先于用户偏好：个人偏好只影响"未进入智能体时"的初始选中（PRD 职责分层）。
 */
const selectedModelKey = computed(
  () =>
    modelKey.value ||
    agentBoundModelKey.value ||
    config.value?.userDefaultModelKey ||
    config.value?.defaultModelKey ||
    config.value?.models[0]?.modelKey ||
    undefined,
);

/** 当前模型是否支持图片输入（不支持时选图直接拦下，避免上传后才被服务端拒绝） */
const currentModelSupportsVision = computed(
  () =>
    config.value?.models.find(
      (item) => item.modelKey === selectedModelKey.value,
    )?.supportsVision === true,
);

/** 已发送附件的预览地址缓存：输入区清空后，消息气泡仍能显示本次上传的图片缩略图 */
const sentAttachmentUrls = useSentAttachmentUrls();

/**
 * 「我的额度」：跟随当前模型拉取生效上限与今日已用量；未注入格式化能力时不展示。
 * 失败静默降级为空（额度提示不是主流程，不能因为抖动把对话页弄挂）。
 */
const quota = ref<AiMyQuotaVo | null>(null);
const quotaHint = computed(() =>
  quota.value ? (props.platform.formatQuotaHint?.(quota.value) ?? '') : '',
);
let quotaRequestSeq = 0;

async function refreshQuota() {
  const modelKey = selectedModelKey.value;
  const seq = ++quotaRequestSeq;
  if (!enabled.value || !modelKey || !props.platform.formatQuotaHint) {
    quota.value = null;
    return;
  }
  try {
    const result = await props.platform.api.myQuota(modelKey);
    if (seq === quotaRequestSeq) {
      quota.value = result;
    }
  } catch {
    if (seq === quotaRequestSeq) {
      quota.value = null;
    }
  }
}

watch([selectedModelKey, enabled], () => void refreshQuota(), {
  immediate: true,
});

/** 图片附件缩略图：本次页面内上传过的图片有本地 url，历史图片回退为文件标签 */
function attachmentUrl(ossId: string) {
  return (
    sentAttachmentUrls.urlOf(ossId) ??
    pendingAttachments.value.find((item) => item.ossId === ossId)?.url
  );
}

function goModelConfig() {
  props.platform.openModelConfig?.();
}

function goAgentConfig() {
  props.platform.openAgentConfig?.();
}

function handleOpenCitation(citation: AiChatCitation) {
  activeCitation.value = citation;
  citationOpen.value = true;
}

async function loadConfig() {
  configLoading.value = true;
  configError.value = '';
  basicChatFallback.value = false;
  // 深链指定智能体时不抢回上次会话，避免覆盖用户明确的跳转目标
  const restoreCandidate =
    persistActiveSession.value && props.initialAgentId === null
      ? readActiveAiSession()
      : null;
  try {
    config.value = await props.platform.api.config();
    const initialAgent = props.initialAgentId
      ? config.value?.agents?.find(
          (item) => String(item.agentId) === String(props.initialAgentId),
        )
      : undefined;
    if (isScoped.value) {
      // 库内问答：作用域已由页面锁定，不能再选智能体（同传两个作用域会被服务端拒绝）
      setAgent(null);
      picking.value = false;
    } else if (initialAgent) {
      // 深链指定智能体：直接进入该智能体会话，不再让用户重复挑选
      setAgent(initialAgent.agentId);
      picking.value = false;
    } else {
      const defaultAgent = config.value?.agents?.find(
        (item) => String(item.agentId) === String(config.value?.defaultAgentId),
      );
      setAgent(defaultAgent?.agentId ?? null);
      // 引导态：仅多智能体时展示卡片墙；单智能体直接进对话，避免一张卡空转
      picking.value =
        props.enableAgentPicker && (config.value?.agents?.length ?? 0) > 1;
    }
    if (!modelKey.value) {
      // 初始选中：智能体绑定 > 用户上次选择 > 系统默认 > 首个启用项。
      // 个人偏好只在"未进入智能体"时生效（见 PRD 职责分层）。
      const agentBound = isScoped.value
        ? undefined
        : agentId.value !== null
          ? boundModelKeyOf(agentId.value)
          : undefined;
      setModel(
        agentBound ??
          config.value?.userDefaultModelKey ??
          config.value?.defaultModelKey ??
          config.value?.models[0]?.modelKey ??
          '',
      );
    }
    if (config.value?.enabled && !isScoped.value) {
      if (restoreCandidate && !sessionId.value) {
        // 先取会话列表拿到权威绑定元数据，再按服务端轮次恢复上次对话
        await refreshSessions();
        await restoreActiveSession(restoreCandidate);
      } else {
        void refreshSessions();
      }
    }
  } catch (caught) {
    configError.value =
      caught instanceof Error ? caught.message : 'AI 能力信息加载失败';
  } finally {
    configLoading.value = false;
  }
}

/** 离开页面时中止在途流后服务端落库可能晚于下次进入：刚保存的快照空轮次时短暂重试一次 */
const RESTORE_RETRY_DELAY_MS = 400;
const RESTORE_RETRY_WINDOW_MS = 15_000;

function wait(ms: number) {
  return new Promise<void>((resolve) => {
    setTimeout(resolve, ms);
  });
}

/** 按本地定位从服务端轮次恢复上次对话；恢复失败不抢占首屏 */
async function restoreActiveSession(
  candidate: AiActiveSessionSnapshot | null,
): Promise<boolean> {
  if (!candidate) {
    return false;
  }
  const seq = ++sessionLoadSeq;
  try {
    let bubbles = await loadTurns(candidate.sessionId);
    if (seq !== sessionLoadSeq) {
      return false;
    }
    if (
      bubbles.length === 0 &&
      Date.now() - candidate.savedAt < RESTORE_RETRY_WINDOW_MS
    ) {
      await wait(RESTORE_RETRY_DELAY_MS);
      if (seq !== sessionLoadSeq) {
        return false;
      }
      bubbles = await loadTurns(candidate.sessionId);
    }
    if (bubbles.length === 0) {
      // 会话已删除或当时零产出未落库：清掉失效定位
      clearActiveAiSession();
      return false;
    }
    const summary = sessions.value.find(
      (item) => item.sessionId === candidate.sessionId,
    );
    if (summary) {
      openSession(
        summary.sessionId,
        summary.modelKey,
        bubbles,
        summary.agentId,
        summary.scopeKind,
        summary.scopeId,
      );
    } else {
      openSession(
        candidate.sessionId,
        candidate.modelKey,
        bubbles,
        candidate.agentId,
        candidate.scopeKind,
        candidate.scopeId,
      );
    }
    historyOpen.value = false;
    picking.value = false;
    await nextTick();
    await messageListRef.value?.scrollToBottom();
    void loadContextUsage();
    void loadCompactions(candidate.sessionId);
    return true;
  } catch {
    // 网络暂不可用等错误：保留定位，本次按普通首屏展示，避免恢复失败弹错误横幅
    return false;
  }
}

/** 指定智能体的绑定模型（无智能体作用域时为 undefined，走默认模型链） */
function boundModelKeyOf(id: ID | null): string | undefined {
  const agent = agentOptions.value.find(
    (item) => String(item.agentId) === String(id),
  );
  return agent?.modelKey;
}

/** 打开历史会话：按服务端轮次重建消息，并沿用会话绑定的模型 */
async function handleSelectSession(session: AiSessionSummaryItem) {
  if (streaming.value) {
    message.warning('生成中，请先停止当前回答再切换会话');
    return;
  }
  if (session.sessionId === sessionId.value) {
    return;
  }
  const seq = ++sessionLoadSeq;
  try {
    const bubbles = await loadTurns(session.sessionId);
    if (seq !== sessionLoadSeq) {
      return;
    }
    openSession(
      session.sessionId,
      session.modelKey,
      bubbles,
      session.agentId,
      session.scopeKind,
      session.scopeId,
    );
    // 从窄屏抽屉或卡片墙进入会话：收起抽屉，回到对话视图
    historyOpen.value = false;
    picking.value = false;
    await messageListRef.value?.scrollToBottom();
    void loadContextUsage();
    void loadCompactions(session.sessionId);
  } catch (caught) {
    if (seq !== sessionLoadSeq) {
      return;
    }
    error.value = caught instanceof Error ? caught.message : '历史会话加载失败';
  }
}

/** 删除会话；若删的是当前会话，本地上下文一并丢弃 */
async function handleRemoveSession(targetSessionId: string) {
  // 当前会话正在生成时禁止删除：服务端删除后本轮落库会与唯一索引冲突
  if (streaming.value && sessionId.value === targetSessionId) {
    message.warning('生成中，暂不能删除当前会话');
    return;
  }
  invalidateSessionLoad();
  const removed = await removeSession(targetSessionId);
  if (!removed) {
    return;
  }
  if (sessionId.value === targetSessionId) {
    // 先清空本地 sessionId，再走统一清理（避免 clear() 重复删除刚删掉的会话）
    sessionId.value = '';
    await clear();
  }
}

/** 新会话：只丢弃当前会话引用，不删除服务端历史（删除走「清空对话」并需确认） */
async function handleNewSession() {
  invalidateSessionLoad();
  picking.value = false;
  historyOpen.value = false;
  newSession();
  if (props.showSessionSidebar) {
    await refreshSessions();
  }
}

/** 首屏卡片选中：切到该智能体，并把卡片上的开场问题直接发出去 */
async function handleAgentPicked(payload: {
  agentId: ID;
  question?: null | string;
}) {
  picking.value = false;
  invalidateSessionLoad();
  await switchAgent(payload.agentId);
  if (payload.question?.trim()) {
    await handleQuickSend(payload.question);
  }
}

/** 平台确认弹窗；缺省用浏览器 confirm（与视图上下文同一兜底） */
async function confirmSwitch(options: AiConfirmOptions): Promise<boolean> {
  return await (props.platform.confirm?.(options) ??
    Promise.resolve(
      globalThis.confirm(`${options.title}\n\n${options.content}`),
    ));
}

/** 「不再提示覆盖确认」记忆键（localStorage；浏览器维度） */
const OVERRIDE_CONFIRM_KEY = 'mud:ai:model-override-confirm-skipped';

function overrideConfirmSkipped(): boolean {
  try {
    return globalThis.localStorage?.getItem(OVERRIDE_CONFIRM_KEY) === '1';
  } catch {
    return false;
  }
}

function rememberOverrideConfirmSkip() {
  try {
    globalThis.localStorage?.setItem(OVERRIDE_CONFIRM_KEY, '1');
  } catch {
    // 隐私模式禁用存储时忽略：仅失去记忆能力，不阻断切换
  }
}

/**
 * 覆盖智能体默认模型前的确认（PRD DES-01）：说明覆盖关系与上下文重置，
 * 提供「本次会话不再提示」记忆；平台未注入复选框能力时回落普通确认。
 */
async function confirmOverrideModel(
  value: string,
  bound: string,
): Promise<boolean> {
  if (overrideConfirmSkipped()) {
    return true;
  }
  const content = `将改用「${modelDisplayName(value)}」（智能体默认为「${modelDisplayName(bound)}」），并开始新会话，当前对话上下文会清空，是否继续？`;
  if (props.platform.confirmWithCheckbox) {
    const result = await props.platform.confirmWithCheckbox({
      title: '切换模型（覆盖智能体默认）',
      content,
      okText: '切换',
      cancelText: '取消',
      checkboxLabel: '本次会话不再提示',
    });
    if (result.confirmed && result.checked) {
      rememberOverrideConfirmSkip();
    }
    return result.confirmed;
  }
  return await confirmSwitch({
    title: '切换模型（覆盖智能体默认）',
    content,
    okText: '切换',
    cancelText: '取消',
  });
}

async function handleAgentChange(value: ID | null) {
  // 锁定态（草稿预览调试）不允许切换：预览通道只认传入的草稿版本
  if (props.lockAgent) {
    return;
  }
  const next = value ?? null;
  if (
    (agentId.value === null && next === null) ||
    String(agentId.value) === String(next)
  ) {
    return;
  }
  if (
    await confirmSwitch({
      title: '切换智能体',
      content:
        '切换智能体后将清空当前显示，下一轮按新发布版本重新开始，是否继续？',
      okText: '切换',
      cancelText: '取消',
    })
  ) {
    picking.value = false;
    invalidateSessionLoad();
    await switchAgent(next);
    // 模型跟随智能体（PRD DES-02）：进入新智能体即回落其绑定模型，
    // 旧模型若非该智能体默认则不再隐式延续（避免"换了助手还挂着上一位的引擎"）
    const target =
      boundModelKeyOf(next) ??
      config.value?.userDefaultModelKey ??
      config.value?.defaultModelKey ??
      config.value?.models[0]?.modelKey;
    if (target && target !== modelKey.value) {
      setModel(target);
    }
  }
}

/**
 * 切换模型 = 开始新会话（服务端会话与本地消息一起清空）。
 * 仅「覆盖智能体默认模型」需要确认（说明覆盖关系与上下文重置）；未覆盖时直接切换，
 * 上下文重置由下一轮服务端阶段帧提示。锁定态下拉已禁用，绕过 UI 直发由后端 model_locked 兜底。
 */
async function handleModelChange(value: string) {
  if (!value || value === selectedModelKey.value) {
    return;
  }
  const bound = agentBoundModelKey.value;
  if (bound !== null && value !== bound) {
    if (!(await confirmOverrideModel(value, bound))) {
      return;
    }
  }
  invalidateSessionLoad();
  await switchModel(value);
  // 偏好已由 switchModel 落库：本地同步「我的默认」标注，避免等下次加载才更新
  if (config.value) {
    config.value.userDefaultModelKey = value;
  }
  refreshSessionsIfVisible();
}

/** 恢复智能体默认模型（PRD DES-01 一键还原；上下文重置由下一轮服务端阶段提示告知） */
async function handleRestoreModel() {
  const bound = agentBoundModelKey.value;
  if (!bound || selectedModelKey.value === bound || streaming.value) {
    return;
  }
  invalidateSessionLoad();
  await switchModel(bound);
  if (config.value) {
    config.value.userDefaultModelKey = bound;
  }
  refreshSessionsIfVisible();
}

/** 失败条目点击重试：只重传该文件，不触发"同意"流程（同意状态已在此前确认） */
async function handleRetryAttachment(uid: string) {
  const ok = await retryAttachment(uid);
  if (!ok) {
    message.warning('附件重试失败，请稍后再试或移除后重选');
  }
}

/** 选择文件后逐个上传；图片在非视觉模型下直接拦下 */
async function handleFilesPicked(files: File[]) {
  if (!attachmentEnabled.value) {
    return;
  }
  const maxFiles = config.value?.attachmentMaxFiles ?? 5;
  for (const file of files) {
    if (
      resolveAttachmentKind(file.name) === 'image' &&
      !currentModelSupportsVision.value
    ) {
      message.warning('当前模型不支持图片输入，请切换支持视觉的模型或改传文档');
      continue;
    }
    await addAttachment(file, maxFiles);
  }
}

/** 真正投递一轮：清空草稿与附件 → 发送 → 失败时还原输入 */
async function deliver(text: string, attachments: AiChatAttachment[]) {
  draft.value = '';
  void messageListRef.value?.scrollToBottom();
  const delivered = await send(text, attachments);
  if (!delivered) {
    // 限流 / AI 未启用：首字都没产出，把输入与附件还原，避免用户重选重传
    draft.value = text;
    return;
  }
  // 先缓存缩略图地址再清空输入区附件，保证气泡里的图片不会降级成文件标签
  sentAttachmentUrls.remember(pendingAttachments.value);
  clearAttachments();
  refreshSessionsIfVisible();
  void refreshQuota();
  void messageListRef.value?.scrollToBottom();
}

async function handleQuickSend(text: string) {
  if (streaming.value || attachmentsUploading.value || !text.trim()) {
    return;
  }
  draft.value = text;
  await handleSend();
}

async function handleSend() {
  if (streaming.value || attachmentsUploading.value) {
    return;
  }
  const text = draft.value;
  const attachments = toRequestAttachments();
  if (!text.trim() && attachments.length === 0) {
    return;
  }

  // 合规：首次带附件需显式同意"内容会发送给第三方模型"，同意后自动续发
  if (
    attachments.length > 0 &&
    config.value?.attachmentRequireConsent &&
    !config.value.attachmentConsented
  ) {
    pendingSend.value = { text, attachments };
    consentOpen.value = true;
    return;
  }

  await deliver(text, attachments);
}

async function handleConsentConfirm() {
  consentSaving.value = true;
  try {
    await props.platform.api.grantConsent();
    if (config.value) {
      config.value.attachmentConsented = true;
    }
    consentOpen.value = false;
    const pending = pendingSend.value;
    pendingSend.value = null;
    if (pending) {
      await deliver(pending.text, pending.attachments);
    }
  } catch (caught) {
    message.error(
      caught instanceof Error ? caught.message : '保存同意状态失败',
    );
  } finally {
    consentSaving.value = false;
  }
}

function handleConsentCancel() {
  consentOpen.value = false;
  pendingSend.value = null;
}

async function handleRevokeConsent() {
  try {
    await props.platform.api.revokeConsent();
    if (config.value) {
      config.value.attachmentConsented = false;
    }
    message.success('已撤回附件使用同意');
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '撤回失败');
  }
}

/** 清空对话 = 删除服务端会话且不可恢复，必须先二次确认，避免误删历史 */
async function handleClear() {
  if (
    !(await confirmSwitch({
      title: '清空对话',
      content: props.showSessionSidebar
        ? '清空会同时删除该会话的历史记录，且不可恢复。如果只想开始新对话，请使用「新会话」。是否继续？'
        : '清空会同时删除该会话的历史记录，且不可恢复，是否继续？',
      okText: '清空',
      cancelText: '取消',
      danger: true,
    }))
  ) {
    return;
  }
  invalidateSessionLoad();
  await clear();
  if (props.showSessionSidebar) {
    await refreshSessions();
  }
}

async function handleRegenerate() {
  await regenerate();
  refreshSessionsIfVisible();
}

async function handleEditResend(id: string, content: string) {
  await editResend(id, content);
  refreshSessionsIfVisible();
}

/** 「保存为文档」需要文档上传权限（与后端端点同一权限码） */
const canSaveDocument = computed(() =>
  props.platform.hasPermission('document:document:upload'),
);

/**
 * 保存为文档（受控生成）：模型只产出内容，写入由用户在对话框中确认后触发；
 * 后端沿用上传权限与扩展名白名单，生成结果为草稿。
 */
const saveDialogOpen = ref(false);
const saveDialogBusy = ref(false);
const saveDialogTitle = ref('');
const saveDialogMarkdown = ref('');

function handleSaveAsDocument(id: string) {
  const bubble = messages.value.find((item) => item.id === id);
  if (!bubble?.content?.trim()) {
    return;
  }
  saveDialogTitle.value = deriveDocumentTitle(bubble.content);
  saveDialogMarkdown.value = bubble.content;
  saveDialogOpen.value = true;
}

async function handleConfirmSaveDocument(payload: AiDocumentSavePayload) {
  if (saveDialogBusy.value) {
    return;
  }
  saveDialogBusy.value = true;
  try {
    const isExcel = payload.format === 'xlsx';
    const documentId = await props.platform.api.generateDocument({
      title: payload.title,
      format: payload.format,
      markdown: isExcel ? undefined : saveDialogMarkdown.value,
      tables: isExcel ? payload.tables : undefined,
      categoryId: 0,
      tagIds: [],
    });
    saveDialogOpen.value = false;
    const openDocumentCenter = props.platform.openDocumentCenter;
    message.success(
      openDocumentCenter
        ? {
            content: h('span', [
              `已保存为文档（ID：${documentId}）`,
              h(
                'a',
                {
                  class: 'ml-2',
                  onClick: () => openDocumentCenter(),
                },
                '打开文档中心',
              ),
            ]),
          }
        : `已保存为文档（ID：${documentId}）`,
    );
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '保存为文档失败');
  } finally {
    saveDialogBusy.value = false;
  }
}

/**
 * 确认 AI 提案：模型只提议，用户点击后由服务端执行；按提案种类给出结果提示。
 */
async function handleConfirmPendingAction() {
  const actionKind = pendingAction.value?.actionKind ?? 'document';
  try {
    const result = await confirmPendingAction();
    if (result === null) {
      return;
    }
    if (!result.success) {
      message.error(result.message || '执行失败');
      return;
    }
    message.success(
      actionKind === 'document' && result.billCode
        ? `已生成文档（ID：${result.billCode}）`
        : result.message || '已完成',
    );
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '执行失败');
  }
}

/** 取消文档提案：不写任何业务数据，仅关闭卡片 */
async function handleCancelPendingAction() {
  try {
    await cancelPendingAction();
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '取消提案失败');
  }
}

onMounted(loadConfig);

// 离开页面必须中止在途流，避免后台继续消费 token 并写入已卸载组件的响应式状态
onBeforeUnmount(stop);
</script>

<template>
  <div
    class="flex h-full min-h-0 flex-col"
    :class="embedded ? 'gap-2' : 'gap-3'"
  >
    <ChatHeader
      v-if="enabled"
      :active-model-key="activeModelKey"
      :agent-model-key="agentBoundModelKey"
      :agent-options="agentOptions"
      :can-manage-models="canManageModels"
      :config="config"
      :degraded-from="degradedFrom"
      :history-enabled="showSessionSidebar"
      :message-count="messages.length"
      :model-locked="modelLocked"
      :model-options="modelOptions"
      :scope-name="isScoped ? scopeName : ''"
      :selected-agent-id="agentId"
      :selected-model-key="selectedModelKey"
      :show-agent-select="!isScoped && !lockAgent"
      :streaming="streaming"
      @clear="handleClear"
      @open-history="openHistoryDrawer"
      @restore-model="handleRestoreModel"
      @revoke-consent="handleRevokeConsent"
      @switch-agent="handleAgentChange"
      @switch-model="handleModelChange"
    />

    <Spin
      :spinning="configLoading"
      :styles="{ container: { height: '100%' } }"
      class="min-h-0 flex-1"
      size="large"
    >
      <div v-if="configError" class="py-10">
        <Alert :message="configError" show-icon type="error">
          <template #action>
            <Button size="small" @click="loadConfig">重试</Button>
          </template>
        </Alert>
      </div>

      <ChatReadiness
        v-else-if="!enabled"
        :can-manage-models="canManageModels"
        :can-open-model-config="Boolean(props.platform.openModelConfig)"
        reason="no-model"
        @open-model-config="goModelConfig"
        @refresh="loadConfig"
      />

      <!-- 有模型但缺已发布智能体：给出发布引导，不阻塞（可先体验基础对话）；库内问答不依赖智能体，不受此限制 -->
      <ChatReadiness
        v-else-if="agentOptions.length === 0 && !isScoped && !basicChatFallback"
        :can-manage-agents="canManageAgents"
        :can-open-agent-config="Boolean(props.platform.openAgentConfig)"
        reason="no-agent"
        @open-agent-config="goAgentConfig"
        @use-basic-chat="basicChatFallback = true"
      />

      <AgentPicker
        v-else-if="picking && !isScoped"
        :agents="agentOptions"
        :can-manage-agents="canManageAgents"
        :selected-agent-id="agentId"
        @pick="handleAgentPicked"
      />

      <div v-else class="flex h-full min-h-0 flex-col gap-3 lg:flex-row">
        <!-- ≥lg：历史侧栏常驻 240px；<lg：改为抽屉，避免出现 160px 横条 -->
        <div
          v-if="showSessionSidebar"
          class="hidden min-h-0 shrink-0 lg:flex lg:w-[240px]"
        >
          <SessionSidebar
            :active-session-id="sessionId"
            :error="sessionsError"
            :has-more="sessionsHasMore"
            :loading="sessionsLoading"
            :sessions="visibleSessions"
            :streaming="streaming"
            @load-more="loadMoreSessions"
            @new="handleNewSession"
            @remove="handleRemoveSession"
            @retry="refreshSessions"
            @select="handleSelectSession"
          />
        </div>

        <div class="flex min-h-0 min-w-0 flex-1 flex-col gap-3">
          <ChatStatusBar
            :error="error"
            :notice="notice"
            :phases="phases"
            :streaming="streaming"
            @close-error="clearError"
            @close-notice="clearNotice"
          />
          <!-- 今日额度：跟随当前模型，剩余为 0 时提示已用尽 -->
          <div
            v-if="quotaHint"
            class="text-muted-foreground flex shrink-0 items-center justify-end gap-1 text-xs"
          >
            {{ quotaHint }}
          </div>
          <!-- 本轮参数调试（PRD-23 G3）：仅管理端注入 platform.debugSampling -->
          <div
            v-if="platform.debugSampling"
            class="flex shrink-0 items-center justify-end gap-2 text-xs"
          >
            <SamplingOverridePopover
              :disabled="streaming"
              :effective-parameters="effectiveParameters"
              @apply="setSamplingOverride"
            />
          </div>
          <ChatMessageList
            ref="messageListRef"
            :attachment-url="attachmentUrl"
            :background-img="
              props.previewAgentBasic?.backgroundImg ??
              selectedAgentBasic?.backgroundImg
            "
            :can-manage-models="canManageModels"
            :commands="
              props.previewAgentBasic?.commands ?? selectedAgentBasic?.commands
            "
            :can-save-document="canSaveDocument"
            :compactions="compactions"
            :messages="messages"
            :open-questions="
              props.previewAgentBasic?.openQuestions ??
              selectedAgentBasic?.openQuestions
            "
            :open-script="
              props.previewAgentBasic?.openScript ??
              selectedAgentBasic?.openScript
            "
            :recommended-questions="recommendedQuestions"
            :streaming="streaming"
            :tools="config?.tools ?? []"
            @configure="goModelConfig"
            @edit-resend="handleEditResend"
            @open-citation="handleOpenCitation"
            @regenerate="handleRegenerate"
            @save-as-document="handleSaveAsDocument"
            @send-text="handleQuickSend"
          />
          <!-- 上下文用量并入输入区底栏，不再单占消息区一行（PRD-08 §6.3） -->
          <ToolActionCard
            v-if="pendingAction"
            :action="pendingAction"
            :loading="pendingActionBusy"
            @cancel="handleCancelPendingAction"
            @confirm="handleConfirmPendingAction"
          />
          <ChatComposer
            v-model="draft"
            :attachment-enabled="attachmentEnabled"
            :attachments="pendingAttachments"
            :can-upload="canUpload"
            :streaming="streaming"
            :uploading="attachmentsUploading"
            @files="handleFilesPicked"
            @remove-attachment="removeAttachment"
            @retry-attachment="handleRetryAttachment"
            @send="handleSend"
            @stop="stop"
          >
            <template #usage>
              <span
                v-if="contextUsage && sessionId"
                class="flex shrink-0 items-center gap-1"
              >
                <span
                  >上下文 {{ Math.round(contextUsage.percent * 100) }}%</span
                >
                <span
                  class="bg-muted inline-block h-1 w-16 overflow-hidden rounded"
                >
                  <span
                    class="block h-full rounded"
                    :class="
                      contextUsage.percent >= 1
                        ? 'bg-destructive'
                        : 'bg-primary'
                    "
                    :style="{
                      width: `${Math.min(100, Math.round(contextUsage.percent * 100))}%`,
                    }"
                  />
                </span>
                <span v-if="contextUsage.compacted">已压缩</span>
              </span>
            </template>
          </ChatComposer>
        </div>
      </div>
    </Spin>

    <Drawer
      :open="historyOpen"
      placement="left"
      size="min(280px, 80vw)"
      title="历史会话"
      @close="historyOpen = false"
    >
      <SessionSidebar
        :active-session-id="sessionId"
        :error="sessionsError"
        :has-more="sessionsHasMore"
        :loading="sessionsLoading"
        :sessions="visibleSessions"
        :streaming="streaming"
        @load-more="loadMoreSessions"
        @new="handleNewSession"
        @remove="handleRemoveSession"
        @retry="refreshSessions"
        @select="handleSelectSession"
      />
    </Drawer>

    <ConsentDialog
      :loading="consentSaving"
      :open="consentOpen"
      @cancel="handleConsentCancel"
      @confirm="handleConsentConfirm"
    />
    <DocumentSaveDialog
      :default-title="saveDialogTitle"
      :loading="saveDialogBusy"
      :markdown="saveDialogMarkdown"
      :open="saveDialogOpen"
      @cancel="saveDialogOpen = false"
      @confirm="handleConfirmSaveDocument"
    />
    <ChatCitationModal v-model:open="citationOpen" :citation="activeCitation" />
  </div>
</template>
