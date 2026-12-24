import type { ID } from '@mud/contracts';
import type { AiChatCitation } from '@mud/contracts/ai';
import type { AiChatBubble, useAiSessions } from '@mud/core/ai';

import type { AiChatUiDeps } from './chat-ui-deps';
import type { useAiAttachments } from './use-ai-attachments';
import type { useAiDocumentSave } from './use-ai-document-save';
import type { useAiPendingActions } from './use-ai-pending-actions';
import type { AiChatRuntime, useAiRuntime } from './use-ai-runtime';
import type { useAiSessionNavigation } from './use-ai-session-navigation';

import {
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from 'vue';

import { $t as t } from '@/locales';

import { copyWithFeedback } from './ai-clipboard';
import { useAiChatActions } from './use-ai-chat-actions';

export type { AiChatComposerHandle, AiChatUiDeps } from './chat-ui-deps';

type SessionsFlow = ReturnType<typeof useAiSessions>;
type RuntimeFlow = ReturnType<typeof useAiRuntime>;
type AttachmentsFlow = ReturnType<typeof useAiAttachments>;
type PendingFlow = ReturnType<typeof useAiPendingActions>;
type DocumentSaveFlow = ReturnType<typeof useAiDocumentSave>;
type NavigationFlow = ReturnType<typeof useAiSessionNavigation>;

/** 输入框最大的高度：超过后内部滚动，避免输入区把聊天区挤没 */
const COMPOSER_MAX_HEIGHT = 120;

const READ_KNOWLEDGE_PERMISSION = 'ai:knowledge:read';

/**
 * AI 对话界面聚合层：草稿、发送/停止、滚动策略、输入区高度、
 * 各弹层开关与引用/复制/推理展开，并负责生命周期与全局事件装配。
 *
 * 依赖方向单向：本层只消费上层组合式函数的返回值，不反向改动其内部状态。
 */
export function useAiChatUi(
  chat: AiChatRuntime,
  sessions: SessionsFlow,
  runtime: RuntimeFlow,
  attachmentsFlow: AttachmentsFlow,
  pendingActions: PendingFlow,
  documentSave: DocumentSaveFlow,
  navigation: NavigationFlow,
  deps: AiChatUiDeps,
) {
  const draft = ref('');
  const reasoningToggled = ref<Record<string, boolean>>({});
  const modelOpen = ref(false);
  const usageOpen = ref(false);
  const citationOpen = ref(false);
  const activeCitation = ref<AiChatCitation | null>(null);

  const canReadKnowledge = computed(() =>
    deps.session.hasPermission(READ_KNOWLEDGE_PERMISSION),
  );
  const pendingAction = computed(() => chat.pendingAction.value);
  const canSend = computed(
    () =>
      deps.online.value &&
      runtime.enabled.value &&
      !chat.streaming.value &&
      !attachmentsFlow.uploading.value &&
      (draft.value.trim().length > 0 || attachmentsFlow.ready.value.length > 0),
  );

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
    const open = !isReasoningOpen(bubble);
    reasoningToggled.value = { ...reasoningToggled.value, [bubble.id]: open };
  }

  function isNearBottom() {
    return deps.messageAreaRef.value?.isNearBottom() ?? true;
  }

  async function scrollToBottom(force = false) {
    await deps.messageAreaRef.value?.scrollToBottom(force);
  }

  function resizeComposer() {
    const el = deps.composerRef.value?.field ?? null;
    if (!el) return;
    el.style.height = 'auto';
    el.style.height = `${Math.min(el.scrollHeight, COMPOSER_MAX_HEIGHT)}px`;
  }

  /** 复制到剪贴板与提示语由 ai-clipboard 统一承担，避免与引用片段两处各写一份 */
  async function copyText(bubble: AiChatBubble) {
    if (!bubble.content) return;
    await copyWithFeedback(bubble.content, t('pages.app.common.copied'));
  }

  /** 原生文件选择：移动浏览器直接唤起相机/相册，避免再引一套上传组件 */
  function pickFile() {
    if (!deps.ensureOnline()) return;
    deps.composerRef.value?.pickFile();
  }

  async function handleSend() {
    if (attachmentsFlow.uploading.value) return;
    if (!deps.ensureOnline()) return;
    // 运行中纠偏：不新建轮次，直接把指令交给服务端在安全边界注入并续跑
    if (chat.streaming.value) {
      const correction = draft.value.trim();
      if (!correction) return;
      if (await chat.preempt(correction)) {
        draft.value = '';
        await scrollToBottom(true);
      }
      return;
    }
    const text = draft.value.trim();
    const files = attachmentsFlow.toRequestAttachments();
    if (!text && files.length === 0) return;
    if (files.length > 0 && !(await attachmentsFlow.ensureAttachmentConsent()))
      return;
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
    attachmentsFlow.rememberSent();
    attachmentsFlow.clear();
    void sessions.refresh();
    void runtime.refreshQuota();
    await scrollToBottom(true);
  }

  async function handleQuickSend(text: string) {
    if (chat.streaming.value) return;
    draft.value = text;
    await handleSend();
  }

  /** 重新生成最后一轮：服务端先回滚再重发，不会让历史出现重复轮次 */
  async function handleRegenerate() {
    if (chat.streaming.value || !deps.ensureOnline()) return;
    await chat.regenerate();
    void sessions.refresh();
    await scrollToBottom(true);
  }

  function stop() {
    chat.stop();
  }

  const actions = useAiChatActions(chat, sessions, attachmentsFlow, {
    draft,
    ensureOnline: deps.ensureOnline,
    invalidateSessionLoad: navigation.invalidateSessionLoad,
    reasoningToggled,
    scrollToBottom,
  });

  async function selectAgent(agentId: ID) {
    const switched = await runtime.selectAgent(agentId);
    if (!switched) return;
    reasoningToggled.value = {};
    await scrollToBottom(true);
  }

  /** 切换模型成功后才关弹层并刷新会话；同模型仅关闭弹层 */
  async function selectModel(modelKey: string) {
    // 用调用前的模型键判定是否真的切换，与原实现一致（状态机不保证同步改写）
    const sameKey = modelKey === chat.modelKey.value;
    const switched = await runtime.selectModel(modelKey);
    if (!switched) return;
    modelOpen.value = false;
    reasoningToggled.value = {};
    if (!sameKey) {
      void sessions.refresh();
      await scrollToBottom(true);
    }
  }

  async function handleNewSession() {
    navigation.newSession();
    draft.value = '';
    reasoningToggled.value = {};
    attachmentsFlow.clear();
    void sessions.refresh();
    await scrollToBottom(true);
  }

  async function handleConfirmSelectSession(
    sessionItem: Parameters<NavigationFlow['confirmSelectSession']>[0],
  ) {
    const opened = await navigation.confirmSelectSession(sessionItem);
    if (!opened) return;
    reasoningToggled.value = {};
    await scrollToBottom(true);
  }

  async function handleRemoveSession(
    sessionItem: Parameters<NavigationFlow['removeSession']>[0],
  ) {
    const removed = await navigation.removeSession(sessionItem);
    // 删掉的是当前会话时按新建处理，本地引用复位但保留服务端历史
    if (removed && chat.sessionId.value === sessionItem.sessionId) {
      await handleNewSession();
    }
  }

  function openUsage() {
    usageOpen.value = true;
    void chat.loadContextUsage();
  }

  /** 引用速读：底部弹层展示片段与来源；有原文读取权限时可回跳知识库定位 */
  function openCitation(citation: AiChatCitation) {
    activeCitation.value = citation;
    citationOpen.value = true;
  }

  async function copyCitationSnippet() {
    const citation = activeCitation.value;
    if (!citation) return;
    await copyWithFeedback(
      citation.snippet,
      t('pages.app.common.copiedSnippet'),
    );
  }

  function openCitationSource(citation: AiChatCitation) {
    citationOpen.value = false;
    void deps.router.push({
      name: 'knowledge',
      query: {
        documentId: String(citation.documentId),
        knowledgeId: String(citation.knowledgeId),
      },
    });
  }

  onMounted(async () => {
    await runtime.loadConfig();
    if (runtime.enabled.value) {
      // 先落作用域再拉历史，避免列表先按普通对话渲染一遍
      await navigation.applyKnowledgeScope();
    }
    if (runtime.enabled.value && deps.network.online) void sessions.refresh();
    await scrollToBottom(true);
  });

  // 离开页面立即中止在途流，避免后台继续消耗 token（纯本地断流，不等服务端收口）
  onBeforeUnmount(() => {
    chat.abort();
    removeResume();
    removeNetwork();
  });

  const removeResume = deps.events.on('app:resume', () => {
    if (runtime.configError.value) void runtime.loadConfig();
  });
  const removeNetwork = deps.events.on('network:change', (value) => {
    deps.online.value = value;
    if (value && runtime.configError.value) void runtime.loadConfig();
  });

  watch(draft, () => void nextTick(resizeComposer));
  // 流式增量也要跟随滚动（用户上翻时自动让位）
  watch(
    () => chat.messages.value,
    () => void scrollToBottom(),
    { deep: true },
  );

  return {
    draft,
    canSend,
    pendingAction,
    canReadKnowledge,
    reasoningToggled,
    modelOpen,
    usageOpen,
    citationOpen,
    activeCitation,
    handleSend,
    handleQuickSend,
    handleRegenerate,
    ...actions,
    stop,
    pickFile,
    resizeComposer,
    scrollToBottom,
    isNearBottom,
    copyText,
    copyCitationSnippet,
    openCitation,
    openCitationSource,
    toggleReasoning,
    isReasoningOpen,
    isLastMessage,
    isLastAssistant,
    openUsage,
    selectAgent,
    selectModel,
    handleNewSession,
    handleConfirmSelectSession,
    handleRemoveSession,
    pendingRows: pendingActions.pendingRows,
    pendingConfirmLabel: pendingActions.pendingConfirmLabel,
    confirmPending: pendingActions.confirmPending,
    cancelPending: pendingActions.cancelPending,
    saveOpen: documentSave.saveOpen,
    saveBusy: documentSave.saveBusy,
    saveTitle: documentSave.saveTitle,
    saveFormat: documentSave.saveFormat,
    saveMarkdown: documentSave.saveMarkdown,
    saveTables: documentSave.saveTables,
    canSaveDocument: documentSave.canSaveDocument,
    openSaveDocument: documentSave.openSaveDocument,
    submitSaveDocument: documentSave.submitSaveDocument,
  };
}
