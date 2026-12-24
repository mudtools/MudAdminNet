<script setup lang="ts">
import type {
  AiAgentModelParameters,
  SetAiTurnFeedbackRequest,
} from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import type { ChatMenuEntry } from './chat-message-menu';

import { computed, nextTick } from 'vue';

import {
  CheckOutlined,
  CopyOutlined,
  DislikeOutlined,
  EditOutlined,
  EllipsisOutlined,
  ExclamationCircleOutlined,
  LikeOutlined,
} from '@antdv-next/icons';
import { isAiFeedbackReasonCode } from '@mud/contracts/ai';

import { useChatCopy } from './chat-copy';
import ChatFeedbackPanel from './chat-feedback-panel.vue';
import ChatMessageDetail from './chat-message-detail.vue';
import { chatMenuEntries } from './chat-message-menu';
import ChatMessageMenu from './chat-message-menu.vue';
import { useChatMessageMeta } from './chat-message-meta';
import { useChatPanels } from './use-chat-panels';

/**
 * 助手气泡操作区（PRD-33 §7.1 / FR-1~FR-5）：
 * 复制 + 赞/踩 + 更多菜单 + 模型/时间元信息；原因浮层与详情浮层为独立子组件。
 *
 * 反馈状态机（点击语义见 §7.1 口径）：
 * - 赞：单击即提交 good；再次点击取消；
 * - 踩：未选中时只进入选中态并展开浮层（不落库）；编辑态再次点击「踩」提交纯点踩；
 *       提交按钮带标签/备注提交；取消/Esc/点击外部撤销本轮选中；
 * - 本地草稿在浮层内维护，落库统一由父级 `useAiFeedback` 完成（乐观更新 + 失败回滚）。
 */
const props = defineProps<{
  /** 仅最后一条助手消息可重新生成 */
  canRegenerate?: boolean;
  /** 既有条件：保存为文档功能权限 + 有正文 */
  canSaveDocument?: boolean;
  debugSampling?: boolean;
  /** 只有最后一条 user 消息可编辑重发（服务端仅支持回滚最后一轮） */
  editable?: boolean;
  /** 本轮生效采样参数（仅管理端「参数调试」开启时展示） */
  effectiveParameters?: AiAgentModelParameters | null;
  item: AiChatBubble;
  /** 该消息反馈请求进行中：禁用赞/踩防重复提交 */
  pending?: boolean;
  /** modelKey → 展示名；缺省回退 modelKey 原文（FR-5.1） */
  resolveModelName?: (modelKey?: null | string) => string;
  streaming: boolean;
}>();

const emit = defineEmits<{
  /** 取消（DELETE）当前反馈 */
  clearFeedback: [];
  /** 编辑重发（仅最后一条 user 消息） */
  edit: [];
  /** 提交/切换反馈（PUT） */
  feedback: [payload: SetAiTurnFeedbackRequest];
  regenerate: [];
  saveAsDocument: [];
}>();

/* ---------------- 面板显隐（菜单 / 反馈浮层 / 详情） ---------------- */

const {
  rootRef,
  dislikeRef,
  moreRef,
  menuRef,
  menuStyle,
  menuOpen,
  draftOpen,
  detailOpen,
  closePanels,
  toggleMenu,
  openDetail,
  openDraftPanel,
} = useChatPanels();

/* ---------------- 复制 ---------------- */

/** 面板容器与「踩」触发键的元素绑定（对象 ref 在模板会自动解包，故用回调） */
function setRootRef(el: unknown) {
  rootRef.value = (el as HTMLElement | undefined) ?? undefined;
}

function setDislikeRef(el: unknown) {
  dislikeRef.value = (el as HTMLButtonElement | undefined) ?? undefined;
}

function setMoreRef(el: unknown) {
  moreRef.value = (el as HTMLButtonElement | undefined) ?? undefined;
}

function setMenuRef(el: unknown) {
  const target = el as
    | { $el?: HTMLElement | undefined }
    | HTMLElement
    | undefined;
  const node = target && '$el' in target ? target.$el : target;
  menuRef.value = node instanceof HTMLElement ? node : undefined;
}

const { copied, copyFailed, copyContent, copyCitations } = useChatCopy({
  citations: () => props.item.citations,
  content: () => props.item.content,
  onClosePanels: closePanels,
});

/* ---------------- 赞 / 踩反馈 ---------------- */

const committed = computed(() => props.item.feedback ?? null);
const liked = computed(() => committed.value?.rating === 'good');
const disliked = computed(() =>
  draftOpen.value ? true : committed.value?.rating === 'bad',
);
/** 赞/踩是否可交互：消息需有 seq（服务端已落库）且不在流式中、非请求中 */
const feedbackDisabled = computed(
  () => props.streaming || props.pending === true || !props.item.seq,
);

const draftInitialTags = computed(() =>
  committed.value?.rating === 'bad'
    ? committed.value.reasonTags.filter(isAiFeedbackReasonCode)
    : [],
);
const draftInitialComment = computed(() =>
  committed.value?.rating === 'bad' ? (committed.value.comment ?? '') : '',
);

function onLike() {
  if (feedbackDisabled.value) {
    return;
  }
  if (draftOpen.value) {
    closePanels();
  }
  if (liked.value) {
    emit('clearFeedback');
    return;
  }
  emit('feedback', { rating: 'good', reasonTags: [], comment: null });
}

function openDraft() {
  openDraftPanel();
}

function onDislike() {
  if (feedbackDisabled.value) {
    return;
  }
  // 编辑态中再次点击「踩」= 只点踩不填原因，直接提交（§7.1 口径）
  if (draftOpen.value) {
    submitDraft([], null);
    return;
  }
  // 已提交的点踩再次点击 = 取消反馈
  if (committed.value?.rating === 'bad') {
    emit('clearFeedback');
    return;
  }
  openDraft();
}

function submitDraft(tags: string[], comment: null | string) {
  closePanels();
  void nextTick(() => dislikeRef.value?.focus());
  emit('feedback', { rating: 'bad', reasonTags: tags, comment });
}

function cancelDraft() {
  closePanels();
  void nextTick(() => dislikeRef.value?.focus());
}

/* ---------------- 元信息（与详情浮层共用一份计算） ---------------- */

const meta = useChatMessageMeta(props);

/* ---------------- 更多菜单 ---------------- */

const menuEntries = computed<ChatMenuEntry[]>(() =>
  chatMenuEntries(props.item, {
    canSaveDocument: props.canSaveDocument,
    canRegenerate: props.canRegenerate,
    hasDetail: meta.hasDetail.value,
  }),
);

function runMenuEntry(entry: ChatMenuEntry) {
  if (entry === 'copy-citation') {
    void copyCitations();
    return;
  }
  closePanels();
  if (entry === 'save-document') {
    emit('saveAsDocument');
    return;
  }
  if (entry === 'regenerate') {
    emit('regenerate');
    return;
  }
  openDetail();
}
</script>

<template>
  <div :ref="setRootRef" class="relative mt-1">
    <div class="flex items-center justify-between gap-2 text-xs">
      <!-- 操作行：常驻可见；流式生成中隐藏赞/踩/更多 -->
      <div class="flex shrink-0 items-center gap-0.5">
        <button
          class="text-muted-foreground hover:text-foreground flex h-6 items-center gap-1 rounded px-1.5 disabled:cursor-not-allowed disabled:opacity-50"
          type="button"
          aria-label="复制"
          title="复制"
          :disabled="!item.content"
          @click="copyContent"
        >
          <CheckOutlined v-if="copied" />
          <CopyOutlined v-else />
          {{ copied ? '已复制' : copyFailed ? '复制失败' : '复制' }}
        </button>

        <button
          v-if="item.role === 'user' && editable"
          class="text-muted-foreground hover:text-foreground flex h-6 items-center gap-1 rounded px-1.5"
          type="button"
          aria-label="编辑"
          title="编辑"
          :disabled="streaming"
          @click="emit('edit')"
        >
          <EditOutlined />
          编辑
        </button>

        <template v-if="!streaming && item.role === 'assistant'">
          <button
            class="flex h-6 w-6 items-center justify-center rounded disabled:cursor-not-allowed disabled:opacity-50"
            type="button"
            :aria-label="liked ? '取消点赞' : '点赞'"
            :aria-pressed="liked"
            :title="liked ? '取消点赞' : '点赞'"
            :class="
              liked
                ? 'text-primary'
                : 'text-muted-foreground hover:text-foreground'
            "
            :disabled="feedbackDisabled"
            @click="onLike"
          >
            <LikeOutlined />
          </button>
          <button
            :ref="setDislikeRef"
            class="flex h-6 w-6 items-center justify-center rounded disabled:cursor-not-allowed disabled:opacity-50"
            type="button"
            :aria-label="
              disliked && !draftOpen
                ? '取消点踩'
                : draftOpen
                  ? '提交点踩'
                  : '点踩'
            "
            :aria-pressed="disliked"
            :title="
              disliked && !draftOpen
                ? '取消点踩'
                : draftOpen
                  ? '提交点踩'
                  : '点踩'
            "
            :class="
              disliked
                ? 'text-destructive'
                : 'text-muted-foreground hover:text-foreground'
            "
            :disabled="feedbackDisabled"
            @click="onDislike"
          >
            <DislikeOutlined />
          </button>
          <button
            v-if="menuEntries.length"
            :ref="setMoreRef"
            class="text-muted-foreground hover:text-foreground flex h-6 w-6 items-center justify-center rounded"
            type="button"
            aria-label="更多操作"
            aria-haspopup="menu"
            :aria-expanded="menuOpen"
            title="更多操作"
            @click="toggleMenu()"
          >
            <EllipsisOutlined />
          </button>
        </template>
      </div>

      <!-- 元信息：常驻可见（FR-1.3）；无可用字段时整行隐藏（FR-5.4） -->
      <div
        v-if="meta.hasMeta.value"
        class="text-muted-foreground ml-auto flex min-w-0 items-center gap-1 text-right text-xs"
      >
        <span
          v-if="meta.modelLabel.value"
          class="flex min-w-0 items-center gap-1"
          :title="meta.degradeTooltip.value || meta.modelLabel.value"
        >
          <span class="truncate">{{ meta.modelLabel.value }}</span>
          <span
            v-if="item.degradedFrom"
            class="text-destructive flex shrink-0 items-center gap-0.5"
          >
            <ExclamationCircleOutlined />
            降级
          </span>
        </span>
        <span
          v-if="meta.relativeTime.value"
          :title="meta.fullTime.value || meta.relativeTime.value"
        >
          {{ meta.relativeTime.value }}
        </span>
      </div>
    </div>

    <!-- 点踩原因浮层（FR-3）：只在提交时落库，取消即撤销选中 -->
    <ChatFeedbackPanel
      v-if="draftOpen"
      :initial-comment="draftInitialComment"
      :initial-tags="draftInitialTags"
      @cancel="cancelDraft"
      @submit="submitDraft"
    />

    <!-- 更多菜单（FR-4）：挂到 body 并按触发按钮 fixed 定位，避免被消息列表滚动容器裁剪 -->
    <Teleport to="body">
      <ChatMessageMenu
        v-if="menuOpen"
        :ref="setMenuRef"
        :entries="menuEntries"
        :style="menuStyle"
        @select="runMenuEntry"
      />
    </Teleport>

    <!-- 消息详情浮层（FR-5.3） -->
    <ChatMessageDetail
      v-if="detailOpen"
      :debug-sampling="debugSampling"
      :effective-parameters="effectiveParameters"
      :item="item"
      :resolve-model-name="resolveModelName"
      @close="closePanels"
    />
  </div>
</template>
