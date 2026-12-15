<script setup lang="ts">
import type { ID } from '@mud/contracts';
import type {
  AiChatAttachment,
  AiChatCitation,
  AiMyQuotaVo,
  AiPendingAction,
  AiRuntimeInfo,
  AiSessionSummaryItem,
  AiWorkflowCompleteDetails,
  AiWorkflowStartDetails,
} from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';
import type { MarkdownTable } from '@mud/markdown';

import {
  computed,
  defineAsyncComponent,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  Dialog,
  Icon,
  showImagePreview,
  showToast,
} from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudSheet from '@/components/MudSheet.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { errorMessage } from '@/utils/errors';
import {
  useAppEventBus,
  useNetwork,
  useRuntime,
  useSession,
} from '@/utils/inject';
import {
  createAiApi,
  deriveDocumentTitle,
  selectVisibleSessions,
  useAiAttachments,
  useAiChat,
  useAiSessions,
  useSentAttachmentUrls,
} from '@mud/core/ai';
import { formatDate } from '@mud/foundation';

/**
 * APP「AI 对话」页（docs/需求说明-05-AI.md）。
 *
 * 与 PC 端共用 `@mud/core/ai` 的状态机（会话隔离、SSE 流式、限流/未启用降级、上下文重置），
 * 只换视图层：APP 不复用 `@mud/ai`（antdv），Markdown 渲染走无 UI 依赖的 `@mud/markdown`。
 *
 * 本期对齐 PC 的会话内能力：附件气泡回显、文档提案确认、保存为文档、思考过程、
 * 模型切换与降级提示、上下文用量、引用回跳知识库、历史作用域过滤。
 */
const API_BASE = import.meta.env.VITE_API_BASE_URL ?? '';

/** Markdown 渲染器（含 markdown-it）独立成异步 chunk，不占首屏体积 */
const MarkdownContent = defineAsyncComponent(
  async () => (await import('@mud/markdown/vue')).MarkdownContent,
);

const SAVE_DOCUMENT_PERMISSION = 'document:document:upload';
const READ_KNOWLEDGE_PERMISSION = 'ai:knowledge:read';

const runtime = useRuntime();
const session = useSession();
const network = useNetwork();
const events = useAppEventBus();
const route = useRoute();
const router = useRouter();
const api = createAiApi(runtime.http);

const chat = useAiChat({
  api,
  streamUrl: `${API_BASE}/ai/chat/stream`,
  getAccessToken: () => runtime.session.accessToken,
  getClientId: () => runtime.clientId,
  onUnauthorized: () => runtime.handleUnauthorized(),
});

const sessions = useAiSessions(api);
const attachments = useAiAttachments(api.upload);
const sentAttachmentUrls = useSentAttachmentUrls();
// 顶层解构给模板用：Vue 只自动解包顶层 ref，嵌套在普通对象里的 ref 需要 .value
const sessionList = sessions.sessions;
const sessionsHasMore = sessions.hasMore;
const attachmentItems = attachments.items;

/** 允许选择的附件类型（服务端仍按扩展名/大小二次校验） */
const ACCEPT_TYPES =
  'image/png,image/jpeg,image/webp,image/gif,.txt,.md,.csv,.json,.log,.docx,.xlsx,.pdf';

/** 输入框最大高度：超过后内部滚动，避免输入区把聊天区挤没 */
const COMPOSER_MAX_HEIGHT = 120;

const config = ref<AiRuntimeInfo>();
const configLoading = ref(true);
const configError = ref('');
const draft = ref('');
const scrollRef = ref<HTMLElement>();
const composerRef = ref<HTMLTextAreaElement>();
const fileInputRef = ref<HTMLInputElement>();
const historyOpen = ref(false);
/** 历史会话打开序号：快速连点时只认最后一次，避免旧响应覆盖新会话 */
let sessionLoadSeq = 0;
/** `network.online` 是普通 getter（非响应式），模板里要用事件把变化同步成 ref */
const online = ref(network.online);

/**
 * OA-09「就本库提问」：知识库页带 `knowledgeId`/`knowledgeName` 跳进来。
 * 作用域以 `chat.knowledgeBaseId` 为准，库名只用于标题与欢迎语（刷新后拿不到时降级为通用文案）。
 */
const knowledgeScopeName = ref('');
const inKnowledgeScope = computed(() => chat.knowledgeBaseId.value !== null);
const knowledgeScopeTitle = computed(() =>
  knowledgeScopeName.value
    ? `知识库 · ${knowledgeScopeName.value}`
    : '知识库问答',
);

const enabled = computed(() => config.value?.enabled === true);
const agents = computed(() => config.value?.agents ?? []);
const currentAgent = computed(() =>
  agents.value.find(
    (item) => String(item.agentId) === String(chat.agentId.value),
  ),
);
/** 当前模型是否支持图片：不支持时选图直接拦下，避免上传后才被服务端拒绝 */
const supportsVision = computed(
  () =>
    config.value?.models.find((item) => item.modelKey === chat.modelKey.value)
      ?.supportsVision === true,
);
const attachmentEnabled = computed(
  () => enabled.value && config.value?.attachmentEnabled === true,
);
const maxFiles = computed(() => config.value?.attachmentMaxFiles ?? 5);
const canSend = computed(
  () =>
    online.value &&
    enabled.value &&
    !chat.streaming.value &&
    !attachments.uploading.value &&
    (draft.value.trim().length > 0 || attachments.ready.value.length > 0),
);

/**
 * 「我的额度」：跟随当前会话绑定模型拉取今日剩余；失败静默降级为空，
 * 额度提示不是主流程，不能因为抖动影响对话页。
 */
const quota = ref<AiMyQuotaVo | null>(null);
let quotaRequestSeq = 0;

async function refreshQuota() {
  const modelKey = chat.modelKey.value;
  const seq = ++quotaRequestSeq;
  if (!enabled.value || !modelKey) {
    quota.value = null;
    return;
  }
  try {
    const result = await api.myQuota(modelKey);
    if (seq === quotaRequestSeq) {
      quota.value = result;
    }
  } catch {
    if (seq === quotaRequestSeq) {
      quota.value = null;
    }
  }
}

watch([() => chat.modelKey.value, enabled], () => void refreshQuota());

/** 双上限全 0 表示不限；否则展示剩余次数与 token（千分位，避免长数字难读） */
const quotaHint = computed(() => {
  const item = quota.value;
  if (!item) {
    return '';
  }
  if (item.callLimit === 0 && item.tokenLimit === 0) {
    return '今日额度：不限';
  }
  return `今日剩余 ${item.remainingCalls.toLocaleString()} 次 / ${item.remainingTokens.toLocaleString()} token`;
});

/** 模型切换：仅在配置了多个模型时提供入口 */
const modelOptions = computed(() => config.value?.models ?? []);
const canSwitchModel = computed(() => modelOptions.value.length > 1);
const currentModel = computed(() =>
  modelOptions.value.find((item) => item.modelKey === chat.modelKey.value),
);
const activeModelLabel = computed(
  () =>
    modelOptions.value.find(
      (item) => item.modelKey === chat.activeModelKey.value,
    )?.displayName ||
    chat.activeModelKey.value ||
    '备用模型',
);
/** 降级提示：按原模型标识记住用户已关闭，同一模型不重复弹出 */
const degradedDismissed = ref('');
const degradedVisible = computed(
  () =>
    chat.degradedFrom.value !== '' &&
    chat.degradedFrom.value !== degradedDismissed.value,
);

/**
 * 上下文用量：低于阈值不提示，≥80% 警示、≥95% 建议开新会话。
 * 百分比与后端同口径（字符预算），已用 token 是估算值，
 * 两者单位不同，剩余只能用百分比表达，不能拿 budgetTokens 直接减 usedTokens。
 */
const usage = computed(() => chat.contextUsage.value);
const usagePercent = computed(() =>
  Math.round((usage.value?.percent ?? 0) * 100),
);
const usageRemainPercent = computed(() =>
  Math.max(0, 100 - usagePercent.value),
);
const usageTone = computed(() =>
  usagePercent.value >= 95
    ? 'is-danger'
    : usagePercent.value >= 80
      ? 'is-warning'
      : '',
);

/** 思考过程展开态：用户手动切换后本轮不再跟随流式状态自动变化 */
const reasoningToggled = ref<Record<string, boolean>>({});

/** 保存为文档 */
const saveOpen = ref(false);
const saveBusy = ref(false);
const saveTitle = ref('');
const saveFormat = ref<'docx' | 'xlsx'>('docx');
const saveMarkdown = ref('');
const saveTables = ref<MarkdownTable[]>([]);
const canSaveDocument = computed(() =>
  session.hasPermission(SAVE_DOCUMENT_PERMISSION),
);
const canReadKnowledge = computed(() =>
  session.hasPermission(READ_KNOWLEDGE_PERMISSION),
);

/**
 * 表格抽取与 Markdown 渲染共用同一个异步 chunk：
 * 静态引入会把 markdown-it 打进对话页首包，这里改为打开保存弹层时才加载。
 */
async function loadTableExtractor() {
  const module = await import('@mud/markdown');
  return module.extractMarkdownTables;
}

/** 历史会话按当前作用域过滤（知识库作用域只看本库；普通对话看全部） */
const currentScope = computed(() =>
  chat.knowledgeBaseId.value
    ? { id: chat.knowledgeBaseId.value, kind: 'knowledge' }
    : null,
);
const visibleSessions = computed(() =>
  selectVisibleSessions(sessionList.value, currentScope.value),
);
const historyEmptyDescription = computed(() =>
  sessionList.value.length > 0
    ? '当前作用域下没有历史会话，可切换智能体或开启新会话。'
    : '在对话页发送第一条消息后，会话会出现在这里。',
);

function isNearBottom() {
  const el = scrollRef.value;
  if (!el) return true;
  return el.scrollHeight - el.scrollTop - el.clientHeight < 80;
}

/** 用户上翻历史时不再强行拉到底，避免阅读中被流式输出打断 */
async function scrollToBottom(force = false) {
  await nextTick();
  const el = scrollRef.value;
  if (el && (force || isNearBottom())) {
    el.scrollTop = el.scrollHeight;
  }
}

function resizeComposer() {
  const el = composerRef.value;
  if (!el) return;
  el.style.height = 'auto';
  el.style.height = `${Math.min(el.scrollHeight, COMPOSER_MAX_HEIGHT)}px`;
}

/** 复制到剪贴板：原生 WebView 常常没有 Clipboard API，降级到 execCommand */
async function copyToClipboard(text: string) {
  if (navigator.clipboard?.writeText) {
    await navigator.clipboard.writeText(text);
    return;
  }
  const area = document.createElement('textarea');
  area.value = text;
  area.setAttribute('readonly', 'readonly');
  area.style.position = 'fixed';
  area.style.opacity = '0';
  document.body.append(area);
  area.select();
  const copied = document.execCommand('copy');
  area.remove();
  if (!copied) {
    throw new Error('当前环境不支持复制，请手动长按选择文本');
  }
}

async function copyText(bubble: AiChatBubble) {
  if (!bubble.content) return;
  try {
    await copyToClipboard(bubble.content);
    showToast({ message: '已复制' });
  } catch (caught) {
    showToast({
      message: caught instanceof Error ? caught.message : '复制失败',
      type: 'fail',
    });
  }
}

/** 离线时所有会发请求的动作都先拦下，避免「转圈后失败」 */
function ensureOnline() {
  if (network.online) return true;
  showToast({ message: '网络已断开，请恢复连接后重试', type: 'fail' });
  return false;
}

async function loadConfig() {
  if (!network.online) {
    configError.value = '网络已断开，请恢复连接后重试。';
    configLoading.value = false;
    return;
  }
  configLoading.value = true;
  configError.value = '';
  try {
    config.value = await api.config();
    if (!chat.modelKey.value) {
      chat.setModel(
        config.value.userDefaultModelKey ??
          config.value.defaultModelKey ??
          config.value.models[0]?.modelKey ??
          '',
      );
    }
    const defaultAgent = agents.value.find(
      (item) => String(item.agentId) === String(config.value?.defaultAgentId),
    );
    if (!chat.agentId.value) {
      chat.setAgent(defaultAgent?.agentId ?? null);
    }
  } catch (caught) {
    configError.value = errorMessage(caught, network.online);
  } finally {
    configLoading.value = false;
  }
}

/**
 * 从知识库页「就本库提问」进入时切到库作用域。
 * 已在同库时直接继续当前会话；已有对话内容时先确认再开新会话
 * （`switchScope` 只丢本地上下文，服务端历史仍可在侧栏回看）。
 */
async function applyKnowledgeScope() {
  const knowledgeId = String(route.query.knowledgeId ?? '');
  if (!knowledgeId) {
    return;
  }
  knowledgeScopeName.value = String(route.query.knowledgeName ?? '');
  if (String(chat.knowledgeBaseId.value ?? '') === knowledgeId) {
    return;
  }
  if (chat.messages.value.length > 0) {
    try {
      await Dialog.confirm({
        message: '将开始与当前知识库的新对话，当前对话会保留在历史中。',
        title: '就本库提问',
      });
    } catch {
      // 用户取消：留在原对话
      return;
    }
  }
  chat.switchScope(knowledgeId);
  await scrollToBottom(true);
}

/** 切换智能体会清空当前上下文，必须二次确认（与 PC 端同一语义） */
async function selectAgent(agentId: ID) {
  if (String(agentId) === String(chat.agentId.value)) {
    return;
  }
  try {
    await Dialog.confirm({
      message: '切换智能体后将清空当前对话，是否继续？',
      title: '切换智能体',
    });
  } catch {
    // 用户取消：保持当前智能体
    return;
  }
  sessionLoadSeq += 1;
  reasoningToggled.value = {};
  await chat.switchAgent(agentId);
  await scrollToBottom(true);
}

/** 切换模型：开始新会话，旧会话仍保留在历史里可回看 */
async function selectModel(modelKey: string) {
  if (modelKey === chat.modelKey.value) {
    modelOpen.value = false;
    return;
  }
  if (!ensureOnline()) {
    return;
  }
  try {
    await Dialog.confirm({
      message: '切换模型将开始新会话，历史会话仍会保留。',
      title: '切换模型',
    });
  } catch {
    return;
  }
  modelOpen.value = false;
  reasoningToggled.value = {};
  await chat.switchModel(modelKey);
  await sessions.refresh();
  await scrollToBottom(true);
}

/**
 * 首次带附件发送前的合规同意：同意状态写服务端并与 PC/业务端共用，
 * 任一端确认后其它端不再重复询问。
 */
async function ensureAttachmentConsent(): Promise<boolean> {
  if (
    !config.value?.attachmentRequireConsent ||
    config.value.attachmentConsented
  ) {
    return true;
  }
  try {
    await Dialog.confirm({
      confirmButtonText: '同意并继续',
      message:
        '你选择的附件内容会随本轮提问发送给第三方模型服务商，用于生成回答。\n请勿上传包含密钥、身份证号、客户隐私等敏感信息的文件。',
      title: '发送附件前请确认',
    });
  } catch {
    return false;
  }
  try {
    await api.grantConsent();
    if (config.value) {
      config.value.attachmentConsented = true;
    }
    return true;
  } catch (caught) {
    showToast({
      message: errorMessage(caught, network.online),
      type: 'fail',
    });
    return false;
  }
}

async function handleSend() {
  if (chat.streaming.value || attachments.uploading.value) {
    return;
  }
  if (!ensureOnline()) {
    return;
  }
  const text = draft.value.trim();
  const files = attachments.toRequestAttachments();
  if (!text && files.length === 0) {
    return;
  }
  if (files.length > 0 && !(await ensureAttachmentConsent())) {
    return;
  }
  draft.value = '';
  await scrollToBottom(true);
  const delivered = await chat.send(text, files);
  if (!delivered) {
    // 首字未产出（限流/未启用）：还原输入与附件，避免用户重选重传
    draft.value = text;
    await scrollToBottom(true);
    return;
  }
  // 先缓存缩略图地址再清空输入区，保证气泡里的图片不会降级成文件标签
  sentAttachmentUrls.remember(attachmentItems.value);
  attachments.clear();
  void sessions.refresh();
  void refreshQuota();
  await scrollToBottom(true);
}

async function handleQuickSend(text: string) {
  if (chat.streaming.value) {
    return;
  }
  draft.value = text;
  await handleSend();
}

/** 重新生成最后一轮：服务端先回滚再重发，不会让历史出现重复轮次 */
async function handleRegenerate() {
  if (chat.streaming.value || !ensureOnline()) {
    return;
  }
  await chat.regenerate();
  void sessions.refresh();
  await scrollToBottom(true);
}

/** 原生文件选择：移动浏览器直接唤起相机/相册，避免再引一套上传组件 */
function pickFile() {
  if (!ensureOnline()) {
    return;
  }
  fileInputRef.value?.click();
}

async function handleFileChange(event: Event) {
  const input = event.target as HTMLInputElement;
  const picked = [...(input.files ?? [])];
  // 清空 value：否则连续选择同一文件不触发 change
  input.value = '';
  if (!ensureOnline()) {
    return;
  }
  for (const file of picked) {
    if (file.type.startsWith('image/') && !supportsVision.value) {
      showToast('当前模型不支持图片输入，请改传文档');
      continue;
    }
    const added = await attachments.add(file, maxFiles.value);
    if (!added) {
      const failed = attachments.items.value.at(-1);
      showToast(failed?.error ?? '附件未添加');
    }
  }
}

async function handleNewSession() {
  historyOpen.value = false;
  sessionLoadSeq += 1;
  // 只丢弃当前会话引用，保留服务端历史（删除会话走历史列表里的删除入口）
  chat.newSession();
  draft.value = '';
  reasoningToggled.value = {};
  attachments.clear();
  await sessions.refresh();
  await scrollToBottom(true);
}

async function openHistory() {
  historyOpen.value = true;
  if (network.online) {
    await sessions.refresh();
  }
}

async function handleSelectSession(sessionItem: AiSessionSummaryItem) {
  if (chat.streaming.value) {
    showToast('请先停止当前生成');
    return;
  }
  if (!ensureOnline()) {
    return;
  }
  const seq = ++sessionLoadSeq;
  try {
    const bubbles = await sessions.loadTurns(sessionItem.sessionId);
    if (seq !== sessionLoadSeq) {
      return;
    }
    chat.openSession(
      sessionItem.sessionId,
      sessionItem.modelKey,
      bubbles,
      sessionItem.agentId,
      sessionItem.scopeKind,
      sessionItem.scopeId,
    );
    historyOpen.value = false;
    reasoningToggled.value = {};
    void chat.loadContextUsage();
    await scrollToBottom(true);
  } catch (caught) {
    if (seq !== sessionLoadSeq) {
      return;
    }
    showToast({
      message: errorMessage(caught, network.online),
      type: 'fail',
    });
  }
}

async function handleRemoveSession(sessionItem: AiSessionSummaryItem) {
  if (!ensureOnline()) {
    return;
  }
  try {
    await Dialog.confirm({
      message: `确认删除「${sessionItem.title || '新会话'}」？删除后不可恢复。`,
      title: '删除会话',
    });
  } catch {
    // 用户取消
    return;
  }
  const removed = await sessions.remove(sessionItem.sessionId);
  if (!removed) {
    showToast(sessions.error.value || '删除会话失败');
    return;
  }
  if (chat.sessionId.value === sessionItem.sessionId) {
    await handleNewSession();
  }
}

/** 打开历史会离开当前对话（本地消息整体替换），已有内容时二次确认避免误点 */
async function confirmSelectSession(sessionItem: AiSessionSummaryItem) {
  if (
    chat.messages.value.length > 0 &&
    chat.sessionId.value !== sessionItem.sessionId
  ) {
    try {
      await Dialog.confirm({
        message: '打开历史会话会离开当前对话，是否继续？',
        title: '切换会话',
      });
    } catch {
      // 用户取消
      return;
    }
  }
  await handleSelectSession(sessionItem);
}

function isLastMessage(bubble: AiChatBubble) {
  return chat.messages.value.at(-1)?.id === bubble.id;
}

function isLastAssistant(bubble: AiChatBubble) {
  return (
    bubble.role === 'assistant' &&
    isLastMessage(bubble) &&
    !chat.streaming.value
  );
}

/** 思考过程：流式中自动展开最后一条，用户手动切换后保持用户选择 */
function isReasoningOpen(bubble: AiChatBubble) {
  const toggled = reasoningToggled.value[bubble.id];
  if (toggled !== undefined) {
    return toggled;
  }
  return chat.streaming.value && isLastMessage(bubble);
}

function toggleReasoning(bubble: AiChatBubble) {
  reasoningToggled.value = {
    ...reasoningToggled.value,
    [bubble.id]: !isReasoningOpen(bubble),
  };
}

/** 历史会话的作用域标签：普通对话不展示 */
function sessionScopeLabel(sessionItem: AiSessionSummaryItem) {
  if (sessionItem.scopeKind === 'knowledge') {
    return '知识库';
  }
  if (
    sessionItem.agentId !== null &&
    sessionItem.agentId !== undefined &&
    String(sessionItem.agentId) !== ''
  ) {
    return '智能体';
  }
  return '';
}

function attachmentUrl(ossId: string) {
  return sentAttachmentUrls.urlOf(ossId);
}

function previewAttachment(file: AiChatAttachment) {
  const url = attachmentUrl(file.ossId);
  if (!url) {
    return;
  }
  showImagePreview({ images: [url], startPosition: 0 });
}

function dismissDegraded() {
  degradedDismissed.value = chat.degradedFrom.value;
}

function openUsage() {
  usageOpen.value = true;
  void chat.loadContextUsage();
}

/** 文档生成成功后的「查看文档」动作（提案确认与保存共用） */
async function askOpenDocument(documentId: ID, title: string) {
  try {
    await Dialog.confirm({
      cancelButtonText: '留在对话',
      confirmButtonText: '查看文档',
      message: '是否立即查看生成的文档？',
      title,
    });
  } catch {
    return;
  }
  void router.push(`/documents/${documentId}`);
}

/** AI 提案：模型只提议，用户确认后由服务端执行；按种类展示结果。 */
async function handleConfirmPending() {
  const action = chat.pendingAction.value;
  if (!action) {
    return;
  }
  const kind = pendingActionKind(action);
  try {
    const result = await chat.confirmPendingAction();
    if (result === null) {
      return;
    }
    if (!result.success) {
      showToast({ message: result.message || '执行失败', type: 'fail' });
      return;
    }
    if (kind === 'document' && result.billCode) {
      await askOpenDocument(result.billCode, '文档已生成');
      return;
    }
    showToast({ message: result.message || '已完成', type: 'success' });
  } catch (caught) {
    showToast({
      message: errorMessage(caught, network.online),
      type: 'fail',
    });
  }
}

function pendingActionKind(action: AiPendingAction) {
  return action.actionKind ?? 'document';
}

/** 发起流程卡片：原话 → 提取值对照行 */
function pendingStartRows(action: AiPendingAction) {
  let details: AiWorkflowStartDetails | null = null;
  if (action.detailsJson) {
    try {
      details = JSON.parse(action.detailsJson) as AiWorkflowStartDetails;
    } catch {
      details = null;
    }
  }
  if (!details) {
    return [];
  }
  const rows: { field: string; quote: string; value: string }[] = [];
  const seen = new Set<string>();
  for (const source of details.variableSources ?? []) {
    seen.add(source.field);
    rows.push({
      field: source.field,
      quote: source.quote,
      value: formatPendingValue(details.variables?.[source.field]),
    });
  }
  for (const [field, value] of Object.entries(details.variables ?? {})) {
    if (!seen.has(field)) {
      rows.push({ field, quote: '', value: formatPendingValue(value) });
    }
  }
  return rows;
}

/** 审批卡片：动作、意见、目标节点（无值不占位） */
function pendingCompleteRows(action: AiPendingAction) {
  let details: AiWorkflowCompleteDetails | null = null;
  if (action.detailsJson) {
    try {
      details = JSON.parse(action.detailsJson) as AiWorkflowCompleteDetails;
    } catch {
      details = null;
    }
  }
  if (!details) {
    return [];
  }
  const rows = [
    { field: '动作', quote: '', value: details.actionLabel || details.action },
  ];
  if (details.comment) {
    rows.push({ field: '意见', quote: '', value: details.comment });
  }
  if (details.targetNode) {
    rows.push({ field: '下一节点', quote: '', value: details.targetNode });
  }
  return rows;
}

/** 按提案种类选择核对行：发起流程走原话对照，待办审批走动作要素。 */
function pendingRows(action: AiPendingAction) {
  return pendingActionKind(action) === 'workflow_complete'
    ? pendingCompleteRows(action)
    : pendingStartRows(action);
}

function formatPendingValue(value: unknown): string {
  if (value === null || value === undefined) {
    return '—';
  }
  if (typeof value === 'string') {
    return value;
  }
  if (typeof value === 'number' || typeof value === 'boolean') {
    return String(value);
  }
  try {
    return JSON.stringify(value);
  } catch {
    return String(value);
  }
}

function pendingConfirmLabel(action: AiPendingAction) {
  const kind = pendingActionKind(action);
  if (kind === 'workflow_start') {
    return '确认发起';
  }
  if (kind === 'workflow_complete') {
    return '确认办理';
  }
  return action.format === 'xlsx' ? '确认生成 Excel' : '确认生成 Word';
}

async function handleCancelPending() {
  try {
    await chat.cancelPendingAction();
    showToast({ message: '已取消生成' });
  } catch (caught) {
    showToast({
      message: errorMessage(caught, network.online),
      type: 'fail',
    });
  }
}

async function openSaveDocument(bubble: AiChatBubble) {
  if (!bubble.content.trim()) {
    return;
  }
  saveMarkdown.value = bubble.content;
  saveTitle.value = deriveDocumentTitle(bubble.content);
  saveFormat.value = 'docx';
  saveTables.value = [];
  saveOpen.value = true;
  try {
    const extract = await loadTableExtractor();
    saveTables.value = extract(bubble.content);
  } catch {
    // 表格抽取失败只影响 xlsx 选项，docx 仍可保存
    saveTables.value = [];
  }
}

async function submitSaveDocument() {
  const title = saveTitle.value.trim();
  if (!title || saveBusy.value) {
    return;
  }
  if (!ensureOnline()) {
    return;
  }
  saveBusy.value = true;
  try {
    const isExcel = saveFormat.value === 'xlsx';
    const documentId = await api.generateDocument({
      categoryId: 0,
      format: saveFormat.value,
      markdown: isExcel ? undefined : saveMarkdown.value,
      tables: isExcel ? saveTables.value : undefined,
      tagIds: [],
      title,
    });
    saveOpen.value = false;
    await askOpenDocument(documentId, '已保存为文档');
  } catch (caught) {
    showToast({
      message: errorMessage(caught, network.online),
      type: 'fail',
    });
  } finally {
    saveBusy.value = false;
  }
}

function attachmentLabel(item: (typeof attachmentItems.value)[number]) {
  if (item.status === 'uploading') {
    return item.progress > 0 ? `${item.progress}%` : '上传中…';
  }
  return item.name;
}

/**
 * 引用速读（§4.6.4）：底部弹层展示片段与来源；有原文读取权限时可回跳知识库定位。
 */
const citationOpen = ref(false);
const activeCitation = ref<AiChatCitation | null>(null);
const modelOpen = ref(false);
const usageOpen = ref(false);

function openCitation(citation: AiChatCitation) {
  activeCitation.value = citation;
  citationOpen.value = true;
}

async function copyCitationSnippet() {
  const citation = activeCitation.value;
  if (!citation) {
    return;
  }
  try {
    await copyToClipboard(citation.snippet);
    showToast({ message: '已复制片段' });
  } catch (caught) {
    showToast({
      message: caught instanceof Error ? caught.message : '复制失败',
      type: 'fail',
    });
  }
}

function openCitationSource(citation: AiChatCitation) {
  citationOpen.value = false;
  void router.push({
    name: 'knowledge',
    query: {
      documentId: String(citation.documentId),
      knowledgeId: String(citation.knowledgeId),
    },
  });
}

/** 回车发送、Shift+回车换行；输入法组字期间的回车交给输入法 */
function handleEnter(event: KeyboardEvent) {
  if (event.isComposing) return;
  event.preventDefault();
  void handleSend();
}

onMounted(async () => {
  await loadConfig();
  if (enabled.value) {
    // 先落作用域再拉历史，避免列表先按普通对话渲染一遍
    await applyKnowledgeScope();
  }
  if (enabled.value && network.online) {
    void sessions.refresh();
  }
  await scrollToBottom(true);
});

// 离开页面中止在途流，避免后台继续消耗 token
onBeforeUnmount(chat.stop);

const removeResume = events.on('app:resume', () => {
  if (configError.value) void loadConfig();
});
const removeNetwork = events.on('network:change', (value) => {
  online.value = value;
  if (value && configError.value) void loadConfig();
});

watch(draft, () => void nextTick(resizeComposer));
// 流式增量也要跟随滚动（用户上翻时自动让位）
watch(
  () => chat.messages.value,
  () => void scrollToBottom(),
  { deep: true },
);

onBeforeUnmount(() => {
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage back class="ai-page" title="AI 对话">
    <div v-if="configLoading" class="ai-state">
      <MudSkeleton :rows="5" variant="list" />
    </div>

    <MudErrorState
      v-else-if="configError"
      :message="configError"
      :offline="!online"
      @retry="loadConfig"
    />

    <div v-else-if="!enabled" class="ai-state">
      <MudEmptyState
        description="请联系管理员在「AI 模型配置」中添加并启用模型。"
        icon="chat-o"
        title="AI 助手暂未就绪"
      />
    </div>

    <template v-else>
      <div class="ai-toolbar">
        <button class="ai-toolbar__btn" type="button" @click="openHistory">
          <Icon name="bars" size="16" />
          历史
        </button>
        <span class="ai-toolbar__title">{{
          inKnowledgeScope
            ? knowledgeScopeTitle
            : currentAgent?.name || 'AI 对话'
        }}</span>
        <div class="ai-toolbar__right">
          <button
            v-if="canSwitchModel"
            class="ai-toolbar__btn"
            type="button"
            aria-label="切换模型"
            @click="modelOpen = true"
          >
            <Icon name="exchange" size="16" />
            <span class="ai-toolbar__model">{{
              currentModel?.displayName || '模型'
            }}</span>
          </button>
          <button
            class="ai-toolbar__btn"
            type="button"
            @click="handleNewSession"
          >
            <Icon name="plus" size="16" />
            新会话
          </button>
        </div>
      </div>

      <div v-if="agents.length > 1 && !inKnowledgeScope" class="ai-agents">
        <button
          v-for="agent in agents"
          :key="String(agent.agentId)"
          class="ai-agent-chip"
          :class="{
            'ai-agent-chip--active':
              String(agent.agentId) === String(chat.agentId.value),
          }"
          type="button"
          @click="selectAgent(agent.agentId)"
        >
          {{ agent.name }}
        </button>
      </div>

      <div v-if="usage || degradedVisible" class="ai-status">
        <button
          v-if="usage"
          class="ai-usage"
          :class="usageTone"
          type="button"
          @click="openUsage"
        >
          上下文 {{ usagePercent }}%
        </button>
        <p v-if="degradedVisible" class="ai-status__degraded">
          模型调用失败，已降级到 {{ activeModelLabel }}
          <button
            class="ai-status__close"
            type="button"
            aria-label="关闭降级提示"
            @click="dismissDegraded"
          >
            ×
          </button>
        </p>
      </div>

      <div
        ref="scrollRef"
        :aria-live="chat.streaming.value ? 'off' : 'polite'"
        class="ai-messages"
        role="log"
      >
        <div v-if="chat.messages.value.length === 0" class="ai-welcome">
          <Icon name="chat-o" size="40" />
          <p class="ai-welcome__title">
            {{ currentAgent?.basic?.openScript || '你好，有什么可以帮你？' }}
          </p>
          <p v-if="inKnowledgeScope" class="ai-welcome__hint">
            回答会优先引用{{
              knowledgeScopeName ? `「${knowledgeScopeName}」` : '当前知识库'
            }}的内容
          </p>
          <div
            v-if="currentAgent?.basic?.openQuestions?.length"
            class="ai-quick"
          >
            <button
              v-for="question in currentAgent.basic.openQuestions.slice(0, 4)"
              :key="question"
              class="ai-quick__item"
              type="button"
              @click="handleQuickSend(question)"
            >
              {{ question }}
            </button>
          </div>
        </div>

        <div
          v-for="bubble in chat.messages.value"
          :key="bubble.id"
          class="ai-bubble"
          :class="`ai-bubble--${bubble.role}`"
        >
          <div v-if="bubble.reasoning" class="ai-reasoning">
            <button
              class="ai-reasoning__toggle"
              type="button"
              :aria-expanded="isReasoningOpen(bubble)"
              @click="toggleReasoning(bubble)"
            >
              <Icon
                :name="isReasoningOpen(bubble) ? 'arrow-up' : 'arrow-down'"
                size="12"
              />
              思考过程
            </button>
            <p v-if="isReasoningOpen(bubble)" class="ai-reasoning__text">
              {{ bubble.reasoning }}
            </p>
          </div>
          <div
            class="ai-bubble__body"
            :class="{ 'ai-bubble__body--user': bubble.role === 'user' }"
          >
            <div
              v-if="bubble.role === 'user' && bubble.attachments?.length"
              class="ai-bubble__attachments"
            >
              <template v-for="file in bubble.attachments" :key="file.ossId">
                <button
                  v-if="file.kind === 'image' && attachmentUrl(file.ossId)"
                  class="ai-bubble__image"
                  type="button"
                  @click="previewAttachment(file)"
                >
                  <img
                    :alt="file.name || '图片附件'"
                    :src="attachmentUrl(file.ossId)"
                  />
                </button>
                <span v-else class="ai-bubble__file">
                  <Icon name="description" size="12" />
                  {{ file.name || '附件' }}
                </span>
              </template>
            </div>
            <template v-if="bubble.role === 'user'">
              {{ bubble.content }}
            </template>
            <MarkdownContent
              v-else
              :content="bubble.content"
              :streaming="chat.streaming.value && isLastMessage(bubble)"
            />
            <span
              v-if="
                bubble.role === 'assistant' &&
                !bubble.content &&
                !bubble.stopped
              "
              class="ai-typing"
              >▍</span
            >
          </div>
          <p v-if="bubble.stopped" class="ai-bubble__stopped">已停止生成</p>
          <p v-if="bubble.error" class="ai-bubble__error">{{ bubble.error }}</p>
          <div class="ai-bubble__actions">
            <button
              class="ai-bubble__btn"
              :aria-label="bubble.role === 'user' ? '复制提问' : '复制回答'"
              :disabled="!bubble.content"
              type="button"
              @click="copyText(bubble)"
            >
              <Icon name="description" size="14" />
              复制
            </button>
            <button
              v-if="
                bubble.role === 'assistant' && canSaveDocument && bubble.content
              "
              class="ai-bubble__btn"
              aria-label="保存为文档"
              type="button"
              @click="openSaveDocument(bubble)"
            >
              <Icon name="notes-o" size="14" />
              存为文档
            </button>
            <button
              v-if="isLastAssistant(bubble)"
              class="ai-bubble__btn"
              aria-label="重新生成回答"
              type="button"
              @click="handleRegenerate"
            >
              <Icon name="replay" size="14" />
              重新生成
            </button>
          </div>
          <div v-if="bubble.citations?.length" class="ai-citations">
            <button
              v-for="citation in bubble.citations"
              :key="citation.chunkId"
              class="ai-citation"
              type="button"
              @click="openCitation(citation)"
            >
              引用：{{ citation.fileName }}
            </button>
          </div>
        </div>
      </div>

      <p v-if="!online" class="ai-notice ai-notice--warning">
        当前处于离线状态，恢复网络后可继续对话。
      </p>
      <p v-if="chat.notice.value" class="ai-notice">
        {{ chat.notice.value }}
      </p>
      <p v-if="chat.error.value" class="ai-notice ai-notice--error">
        {{ chat.error.value }}
      </p>

      <div
        v-if="chat.recommendedQuestions.value.length && !chat.streaming.value"
        class="ai-quick ai-quick--bottom"
      >
        <button
          v-for="question in chat.recommendedQuestions.value"
          :key="question"
          class="ai-quick__item"
          type="button"
          @click="handleQuickSend(question)"
        >
          {{ question }}
        </button>
      </div>

      <div v-if="chat.pendingAction.value" class="ai-pending">
        <p class="ai-pending__title">
          {{ chat.pendingAction.value.title }}
        </p>
        <p class="ai-pending__summary">
          {{ chat.pendingAction.value.summary }}
        </p>
        <ul
          v-if="pendingRows(chat.pendingAction.value).length"
          class="ai-pending__rows"
        >
          <li
            v-for="row in pendingRows(chat.pendingAction.value)"
            :key="row.field"
          >
            <span class="ai-pending__field">{{ row.field }}</span>
            <span class="ai-pending__value">
              <template v-if="row.quote">“{{ row.quote }}”→</template
              >{{ row.value }}
            </span>
          </li>
        </ul>
        <div class="ai-pending__actions">
          <button
            class="ai-pending__btn is-primary"
            :disabled="chat.pendingActionBusy.value"
            type="button"
            @click="handleConfirmPending"
          >
            {{ pendingConfirmLabel(chat.pendingAction.value) }}
          </button>
          <button
            class="ai-pending__btn"
            :disabled="chat.pendingActionBusy.value"
            type="button"
            @click="handleCancelPending"
          >
            取消
          </button>
        </div>
      </div>

      <div v-if="attachmentItems.length" class="ai-attachments">
        <div
          v-for="item in attachmentItems"
          :key="item.uid"
          class="ai-attachment"
          :class="{ 'ai-attachment--error': item.status === 'error' }"
        >
          <Icon
            :name="item.kind === 'image' ? 'photo-o' : 'description'"
            size="14"
          />
          <span class="ai-attachment__name">{{ attachmentLabel(item) }}</span>
          <button
            v-if="item.status === 'error'"
            class="ai-attachment__btn"
            :aria-label="`重试上传 ${item.name}`"
            type="button"
            @click="attachments.retry(item.uid)"
          >
            重试
          </button>
          <button
            class="ai-attachment__btn"
            :aria-label="`移除附件 ${item.name}`"
            type="button"
            @click="attachments.remove(item.uid)"
          >
            <Icon name="cross" size="12" />
          </button>
        </div>
      </div>

      <p v-if="quotaHint" class="ai-quota">{{ quotaHint }}</p>

      <div class="ai-composer">
        <button
          v-if="attachmentEnabled"
          class="ai-composer__icon"
          aria-label="选择附件"
          :disabled="chat.streaming.value || attachments.uploading.value"
          type="button"
          @click="pickFile"
        >
          <Icon name="photograph" size="20" />
        </button>
        <input
          ref="fileInputRef"
          :accept="ACCEPT_TYPES"
          class="ai-file-input"
          multiple
          type="file"
          @change="handleFileChange"
        />
        <textarea
          ref="composerRef"
          v-model="draft"
          aria-label="输入你的问题"
          class="ai-composer__field"
          :disabled="chat.streaming.value"
          maxlength="8000"
          placeholder="输入你的问题…"
          rows="1"
          @keydown.enter.exact="handleEnter"
        />
        <button
          v-if="chat.streaming.value"
          class="ai-composer__btn"
          type="button"
          @click="chat.stop"
        >
          停止
        </button>
        <button
          v-else
          class="ai-composer__btn is-primary"
          :disabled="!canSend"
          type="button"
          @click="handleSend"
        >
          发送
        </button>
      </div>

      <MudSheet v-model="historyOpen" title="历史会话">
        <div class="ai-history__list">
          <div
            v-if="sessions.error.value && !sessionList.length"
            class="ai-history__error"
          >
            <p>{{ sessions.error.value }}</p>
            <button
              class="ai-history__retry"
              type="button"
              @click="sessions.refresh()"
            >
              重试
            </button>
          </div>
          <MudEmptyState
            v-else-if="!visibleSessions.length && !sessions.loading.value"
            :description="historyEmptyDescription"
            icon="chat-o"
            title="还没有历史会话"
          />
          <div
            v-for="item in visibleSessions"
            :key="item.sessionId"
            class="ai-history__row"
          >
            <button
              class="ai-history__item"
              type="button"
              @click="confirmSelectSession(item)"
            >
              <span class="ai-history__title">{{
                item.title || '新会话'
              }}</span>
              <span class="ai-history__meta">
                {{ formatDate(item.lastMessageAt, 'MM-DD HH:mm') }} ·
                {{ item.turnCount }} 轮
                <span v-if="sessionScopeLabel(item)" class="ai-history__scope">
                  {{ sessionScopeLabel(item) }}
                </span>
              </span>
            </button>
            <button
              class="ai-history__del"
              :aria-label="`删除会话 ${item.title || '新会话'}`"
              type="button"
              @click="handleRemoveSession(item)"
            >
              <Icon name="delete-o" size="16" />
            </button>
          </div>
          <p v-if="sessions.loading.value" class="ai-history__loading">
            <Icon name="loading" size="14" />
            加载中…
          </p>
          <button
            v-if="sessionsHasMore"
            class="ai-history__more"
            type="button"
            @click="sessions.loadMore()"
          >
            加载更多
          </button>
        </div>
      </MudSheet>

      <MudSheet v-model="modelOpen" title="选择模型">
        <div class="ai-options">
          <button
            v-for="model in modelOptions"
            :key="model.modelKey"
            class="ai-option"
            :class="{
              'is-active': model.modelKey === chat.modelKey.value,
            }"
            type="button"
            @click="selectModel(model.modelKey)"
          >
            <span class="ai-option__name">{{ model.displayName }}</span>
            <span v-if="model.supportsVision" class="ai-option__tag">
              视觉
            </span>
          </button>
        </div>
      </MudSheet>

      <MudSheet v-model="usageOpen" title="上下文用量">
        <div v-if="usage" class="ai-usage-detail">
          <p class="ai-usage-detail__row">
            已用约 {{ usage.usedTokens }} tokens（估算）
          </p>
          <p class="ai-usage-detail__row">
            预算占用 {{ usagePercent }}%，剩余 {{ usageRemainPercent }}%
          </p>
          <p class="ai-usage-detail__row">
            预算上限 {{ usage.budgetTokens }} 字符（与历史裁剪同一口径）
          </p>
          <p v-if="usage.compacted" class="ai-usage-detail__hint">
            历史已裁剪，摘要占用 {{ usage.summaryTokens }} tokens。
          </p>
          <p v-if="usagePercent >= 95" class="ai-usage-detail__hint is-danger">
            上下文接近上限，建议开启新会话。
          </p>
        </div>
        <MudEmptyState
          v-else
          description="发送第一条消息后可查看上下文用量。"
          icon="chart-trending-o"
          title="暂无用量数据"
        />
      </MudSheet>

      <MudSheet v-model="citationOpen" title="引用片段">
        <div v-if="activeCitation" class="ai-citation-detail">
          <p class="ai-citation-detail__meta">
            {{ activeCitation.knowledgeName }} · {{ activeCitation.fileName }} ·
            第 {{ activeCitation.chunkNo }} 段
          </p>
          <p class="ai-citation-detail__snippet">
            {{ activeCitation.snippet }}
          </p>
          <div class="ai-citation-detail__actions">
            <button
              v-if="canReadKnowledge"
              class="ai-citation-detail__copy"
              type="button"
              @click="openCitationSource(activeCitation)"
            >
              <Icon name="link-o" size="16" />
              查看原文
            </button>
            <button
              class="ai-citation-detail__copy"
              type="button"
              @click="copyCitationSnippet"
            >
              <Icon name="description" size="16" />
              复制片段
            </button>
          </div>
        </div>
      </MudSheet>

      <MudSheet v-model="saveOpen" title="保存为文档">
        <div class="ai-save">
          <label class="ai-save__field">
            <span class="ai-save__label">标题</span>
            <input
              v-model="saveTitle"
              class="ai-save__input"
              maxlength="120"
              placeholder="请输入文档标题"
            />
          </label>
          <div class="ai-save__formats">
            <button
              class="ai-save__format"
              :class="{ 'is-active': saveFormat === 'docx' }"
              type="button"
              @click="saveFormat = 'docx'"
            >
              Word（docx）
            </button>
            <button
              class="ai-save__format"
              :class="{ 'is-active': saveFormat === 'xlsx' }"
              :disabled="saveTables.length === 0"
              type="button"
              @click="saveFormat = 'xlsx'"
            >
              Excel（xlsx）
            </button>
          </div>
          <p class="ai-save__hint">
            {{
              saveTables.length === 0
                ? '本条回答中没有表格，暂不支持导出 Excel。'
                : `检测到 ${saveTables.length} 个表格，导出 Excel 时每个表格一个工作表。`
            }}
          </p>
          <button
            class="ai-save__submit"
            :disabled="saveBusy || !saveTitle.trim()"
            type="button"
            @click="submitSaveDocument"
          >
            {{ saveBusy ? '保存中…' : '保存为草稿' }}
          </button>
        </div>
      </MudSheet>
    </template>
  </MudPage>
</template>

<style scoped>
/*
 * 定高布局：本页路由已设置 meta.hideTabbar，根节点直接占满视口，
 * 消息区内部滚动，输入区永远留在可视区底部（底部安全区由输入区内边距兜住）。
 */
.ai-page {
  height: 100dvh;
  overflow: hidden;
  background: var(--mud-color-background);
}

.ai-page :deep(.mud-page__body) {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.ai-state {
  display: flex;
  flex: 1;
  flex-direction: column;
  justify-content: center;
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.ai-toolbar {
  display: flex;
  flex: 0 0 auto;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: space-between;
  padding: var(--mud-space-2) var(--mud-mobile-page-gutter) 0;
}

.ai-toolbar__right {
  display: flex;
  flex: 0 0 auto;
  gap: var(--mud-space-1);
  align-items: center;
}

.ai-toolbar__model {
  max-width: 80px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ai-toolbar__btn {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
  background: transparent;
  border: 0;
}

.ai-toolbar__title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.ai-status {
  display: flex;
  flex: 0 0 auto;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  align-items: center;
  padding: var(--mud-space-1) var(--mud-mobile-page-gutter) 0;
}

.ai-usage {
  min-height: 32px;
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-full);
}

.ai-usage.is-warning {
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-color: var(--mud-color-warning);
}

.ai-usage.is-danger {
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
  border-color: var(--mud-color-danger);
}

.ai-status__degraded {
  display: flex;
  gap: var(--mud-space-1);
  align-items: center;
  padding: var(--mud-space-1) var(--mud-space-2);
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}

.ai-status__close {
  min-width: 24px;
  min-height: 24px;
  padding: 0;
  font-size: var(--mud-font-size-medium);
  line-height: 1;
  color: inherit;
  background: transparent;
  border: 0;
}

.ai-agents {
  display: flex;
  flex: 0 0 auto;
  gap: var(--mud-space-2);
  padding: var(--mud-space-2) var(--mud-mobile-page-gutter) 0;
  overflow-x: auto;
}

.ai-agent-chip {
  flex: 0 0 auto;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-4);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-full);
}

.ai-agent-chip--active {
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.ai-messages {
  flex: 1 1 auto;
  min-height: 0;
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
  overflow-y: auto;
  overscroll-behavior: contain;
}

.ai-welcome {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
  align-items: center;
  padding: var(--mud-space-6) var(--mud-space-3);
  color: var(--mud-color-text-tertiary);
  text-align: center;
}

.ai-welcome__title {
  margin: 0;
  font-size: var(--mud-font-size-medium);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text-secondary);
}

.ai-welcome__hint {
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-tertiary);
}

.ai-bubble {
  display: flex;
  flex-direction: column;
  margin-bottom: var(--mud-space-3);
}

.ai-bubble--user {
  align-items: flex-end;
}

.ai-bubble__body {
  max-width: 85%;
  padding: var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text);
  overflow-wrap: break-word;
  background: var(--mud-color-surface);
  border-radius: var(--mud-radius-lg);
}

.ai-bubble__body--user {
  color: var(--mud-color-on-primary);
  white-space: pre-wrap;
  background: var(--mud-color-primary);
}

.ai-reasoning {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-1);
  max-width: 85%;
  margin-bottom: var(--mud-space-1);
}

.ai-reasoning__toggle {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  align-self: flex-start;
  min-height: 32px;
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
  background: transparent;
  border: 0;
}

.ai-reasoning__text {
  max-height: 40vh;
  padding: var(--mud-space-2) var(--mud-space-3);
  margin: 0;
  overflow-y: auto;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
  white-space: pre-wrap;
  background: var(--mud-color-surface-sunken);
  border-left: 2px solid var(--mud-color-border);
  border-radius: var(--mud-radius-sm);
}

.ai-bubble__attachments {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  margin-bottom: var(--mud-space-2);
}

.ai-bubble__image {
  width: 96px;
  height: 96px;
  padding: 0;
  overflow: hidden;
  background: var(--mud-color-surface-sunken);
  border: 0;
  border-radius: var(--mud-radius-md);
}

.ai-bubble__image img {
  width: 100%;
  height: 100%;
  object-fit: cover;
}

.ai-bubble__file {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  max-width: 100%;
  padding: var(--mud-space-1) var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  color: inherit;
  background: rgb(127 127 127 / 18%);
  border-radius: var(--mud-radius-sm);
}

.ai-bubble__error {
  max-width: 85%;
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-danger-text);
}

.ai-bubble__stopped {
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.ai-bubble__actions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-1);
  margin-top: var(--mud-space-1);
}

.ai-bubble__btn {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-secondary);
  background: transparent;
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-bubble__btn:disabled {
  color: var(--mud-color-text-disabled);
}

.ai-typing {
  opacity: 0.5;
}

.ai-citations {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  margin-top: var(--mud-space-1);
}

.ai-citation {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-notice {
  flex: 0 0 auto;
  padding: var(--mud-space-2) var(--mud-space-3);
  margin: 0 var(--mud-mobile-page-gutter) var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface);
  border-radius: var(--mud-radius-md);
}

.ai-notice--warning {
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
}

.ai-notice--error {
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
}

.ai-quick {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  justify-content: center;
}

.ai-quick--bottom {
  flex: 0 0 auto;
  justify-content: flex-start;
  padding: 0 var(--mud-mobile-page-gutter) var(--mud-space-2);
}

.ai-quick__item {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  text-align: left;
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-primary);
  border-radius: var(--mud-radius-md);
}

.ai-pending {
  display: flex;
  flex: 0 0 auto;
  flex-direction: column;
  gap: var(--mud-space-1);
  padding: var(--mud-space-3);
  margin: 0 var(--mud-mobile-page-gutter) var(--mud-space-2);
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-primary);
  border-radius: var(--mud-radius-md);
}

.ai-pending__title {
  margin: 0;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  color: var(--mud-color-text);
}

.ai-pending__summary {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
}

.ai-pending__rows {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-1);
  padding: var(--mud-space-2);
  margin: 0;
  list-style: none;
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-md);
}

.ai-pending__rows li {
  display: flex;
  gap: var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
}

.ai-pending__field {
  flex: 0 0 6rem;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ai-pending__value {
  flex: 1;
  min-width: 0;
  word-break: break-all;
}

.ai-pending__actions {
  display: flex;
  gap: var(--mud-space-2);
  margin-top: var(--mud-space-1);
}

.ai-pending__btn {
  flex: 1;
  min-height: var(--mud-mobile-touch-target);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface-sunken);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-pending__btn.is-primary {
  color: var(--mud-color-on-primary);
  background: var(--mud-color-primary);
}

.ai-pending__btn:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
}

.ai-attachments {
  display: flex;
  flex: 0 0 auto;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  padding: 0 var(--mud-mobile-page-gutter) var(--mud-space-2);
}

.ai-attachment {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  max-width: 100%;
  padding: 0 var(--mud-space-1) 0 var(--mud-space-3);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface);
  border-radius: var(--mud-radius-full);
}

.ai-attachment--error {
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
}

.ai-attachment__name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ai-attachment__btn {
  display: inline-flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  padding: 0;
  font-size: var(--mud-font-size-xs);
  color: inherit;
  background: transparent;
  border: 0;
}

.ai-file-input {
  display: none;
}

.ai-quota {
  flex: 0 0 auto;
  padding: var(--mud-space-1) var(--mud-mobile-page-gutter) 0;
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-secondary);
  text-align: right;
}

.ai-composer {
  display: flex;
  flex: 0 0 auto;
  gap: var(--mud-space-2);
  align-items: flex-end;
  padding: var(--mud-space-2) var(--mud-mobile-page-gutter)
    calc(var(--mud-space-2) + env(safe-area-inset-bottom));
  background: var(--mud-color-surface);
  border-top: 1px solid var(--mud-color-border);
}

.ai-composer__icon {
  display: inline-flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface-sunken);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-composer__icon:disabled {
  color: var(--mud-color-text-disabled);
}

.ai-composer__field {
  flex: 1 1 auto;
  min-width: 0;
  min-height: var(--mud-mobile-touch-target);
  max-height: 120px;
  padding: var(--mud-space-2) var(--mud-space-3);
  font-family: inherit;
  font-size: var(--mud-font-size-medium);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text);
  resize: none;
  outline: none;
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-md);
}

.ai-composer__field:focus {
  border-color: var(--mud-color-primary);
}

.ai-composer__btn {
  flex: 0 0 auto;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-4);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  background: var(--mud-color-surface-sunken);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-composer__btn.is-primary {
  color: var(--mud-color-on-primary);
  background: var(--mud-color-primary);
}

.ai-composer__btn:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
}

.ai-history__list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-1);
}

.ai-history__error {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  align-items: center;
  padding: var(--mud-space-6) var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-danger-text);
  text-align: center;
}

.ai-history__error p {
  margin: 0;
}

.ai-history__retry {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-4);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-history__row {
  display: flex;
  gap: var(--mud-space-1);
  align-items: center;
  border-bottom: 1px solid var(--mud-color-border);
}

.ai-history__item {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
  min-height: var(--mud-mobile-touch-target);
  padding: var(--mud-space-3) var(--mud-space-2);
  font: inherit;
  color: var(--mud-color-text);
  text-align: left;
  background: transparent;
  border: 0;
}

.ai-history__title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  white-space: nowrap;
}

.ai-history__meta {
  display: flex;
  gap: var(--mud-space-1);
  align-items: center;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.ai-history__scope {
  padding: 0 var(--mud-space-1);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-sm);
}

.ai-history__del {
  display: inline-flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text-tertiary);
  background: transparent;
  border: 0;
}

.ai-history__loading {
  display: flex;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  padding: var(--mud-space-3) 0;
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.ai-history__more {
  min-height: var(--mud-mobile-touch-target);
  margin-top: var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-options {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-1);
}

.ai-option {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: space-between;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  text-align: left;
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-md);
}

.ai-option.is-active {
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.ai-option__name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ai-option__tag {
  flex: 0 0 auto;
  padding: 0 var(--mud-space-1);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-sm);
}

.ai-usage-detail {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
}

.ai-usage-detail__row {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text);
}

.ai-usage-detail__hint {
  padding: var(--mud-space-2) var(--mud-space-3);
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}

.ai-usage-detail__hint.is-danger {
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
}

.ai-citation-detail {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
}

.ai-citation-detail__meta {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.ai-citation-detail__snippet {
  max-height: 40vh;
  margin: 0;
  overflow-y: auto;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-text);
  white-space: pre-wrap;
}

.ai-citation-detail__actions {
  display: flex;
  gap: var(--mud-space-2);
  justify-content: flex-end;
}

.ai-citation-detail__copy {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-4);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-save {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
}

.ai-save__field {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-1);
}

.ai-save__label {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-secondary);
}

.ai-save__input {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-family: inherit;
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  background: var(--mud-color-surface-sunken);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-md);
}

.ai-save__formats {
  display: flex;
  gap: var(--mud-space-2);
}

.ai-save__format {
  flex: 1;
  min-height: var(--mud-mobile-touch-target);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
  background: var(--mud-color-surface-sunken);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-full);
}

.ai-save__format.is-active {
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.ai-save__format:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
  border-color: var(--mud-color-border);
}

.ai-save__hint {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.ai-save__submit {
  min-height: var(--mud-mobile-touch-target);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-on-primary);
  background: var(--mud-color-primary);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.ai-save__submit:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
}
</style>
