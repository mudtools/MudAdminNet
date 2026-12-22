<script setup lang="ts">
import type { AiChatBubble } from '@mud/core/ai';

import { computed, nextTick, onBeforeUnmount, ref } from 'vue';

import {
  CheckOutlined,
  CloseOutlined,
  CopyOutlined,
  DownOutlined,
  EditOutlined,
  ExclamationCircleOutlined,
  FileImageOutlined,
  FileTextOutlined,
  ReloadOutlined,
  RightOutlined,
  RobotOutlined,
  SaveOutlined,
  SendOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { resolveCitation } from '@mud/core/ai';
import { Alert, Button, Image, Tag, TextArea } from 'antdv-next';

import { copyText } from '../clipboard';
import ChatCitations from './chat-citations.vue';
import ChatMarkdown from './chat-markdown.vue';

const props = defineProps<{
  /** 图片附件缩略图地址（本次会话内上传过的图片才有） */
  attachmentUrl?: (ossId: string) => string | undefined;
  /** 仅最后一条助手消息可重新生成（服务端只支持回滚最后一轮） */
  canRegenerate?: boolean;
  /** 是否显示「保存为文档」（需要 document:document:upload 功能权限） */
  canSaveDocument?: boolean;
  /** 只有最后一条 user 消息可编辑重发（服务端仅支持回滚最后一轮） */
  editable?: boolean;
  item: AiChatBubble;
  streaming: boolean;
}>();

const emit = defineEmits<{
  editResend: [id: string, content: string];
  openCitation: [citation: NonNullable<AiChatBubble['citations']>[number]];
  regenerate: [];
  saveAsDocument: [];
}>();

const copied = ref(false);
const copyFailed = ref(false);
const editing = ref(false);
const rootRef = ref<HTMLElement>();
const citationsRef = ref<{ focusCitation: (index: number) => void }>();
const editDraft = ref('');
const editRef = ref<{ focus: () => void }>();

/**
 * 思考过程折叠态：流式中且尚无正文时默认展开；
 * 用户手动切换后保持其选择，不再跟随流式状态自动收起。
 */
const reasoningManual = ref<boolean>();
const reasoningOpen = computed(
  () => reasoningManual.value ?? (props.streaming && !props.item.content),
);

function toggleReasoning() {
  reasoningManual.value = !reasoningOpen.value;
}

async function copyContent() {
  try {
    await copyText(props.item.content);
    copied.value = true;
    copyFailed.value = false;
  } catch {
    copied.value = false;
    copyFailed.value = true;
  }
  window.setTimeout(() => {
    copied.value = false;
    copyFailed.value = false;
  }, 1500);
}

async function startEdit() {
  editDraft.value = props.item.content;
  editing.value = true;
  await nextTick();
  editRef.value?.focus();
}

function cancelEdit() {
  editing.value = false;
}

function submitEdit() {
  editing.value = false;
  emit('editResend', props.item.id, editDraft.value);
}

/** 正文角标点击：滚动定位到来源区的对应片段并高亮 */
function focusCitationCard(index: number) {
  citationsRef.value?.focusCitation(index);
}

let citeFlashTimer: number | undefined;
let citeFlashEl: HTMLElement | null = null;

/** 来源编号点击：回跳并高亮正文中的 [k] 角标 */
function flashCiteInAnswer(index: number) {
  const el = rootRef.value?.querySelector<HTMLElement>(
    `.mud-md-cite[data-cite-index="${index}"]`,
  );
  if (!el) {
    return;
  }
  if (citeFlashTimer !== undefined) {
    window.clearTimeout(citeFlashTimer);
  }
  citeFlashEl?.classList.remove('mud-cite-flash');
  citeFlashEl = el;
  el.classList.add('mud-cite-flash');
  el.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  citeFlashTimer = window.setTimeout(() => {
    citeFlashTimer = undefined;
    citeFlashEl?.classList.remove('mud-cite-flash');
    citeFlashEl = null;
  }, 1600);
}

onBeforeUnmount(() => {
  if (citeFlashTimer !== undefined) {
    window.clearTimeout(citeFlashTimer);
  }
});

/** 悬浮卡「查看详情」按 1 基编号解析引用并打开详情 */
function openCitationDetail(index: number) {
  const citation = resolveCitation(props.item.citations, index);
  if (citation) {
    emit('openCitation', citation);
  }
}

/** 编辑态回车提交；输入法组字期间的回车交给输入法，避免中文选词被误提交 */
function handleEditEnter(event: KeyboardEvent) {
  if (event.isComposing) {
    return;
  }
  event.preventDefault();
  submitEdit();
}
</script>

<template>
  <div
    ref="rootRef"
    class="group flex gap-3"
    :class="item.role === 'user' ? 'justify-end' : 'justify-start'"
  >
    <!-- 角色标识：对话里区分「我」与「AI 助手」，窄屏也保留 -->
    <span
      v-if="item.role === 'assistant'"
      aria-hidden="true"
      class="bg-primary/10 text-primary mt-6 flex size-7 shrink-0 items-center justify-center rounded-full text-sm"
    >
      <RobotOutlined />
    </span>
    <div
      class="flex max-w-[78%] min-w-0 flex-col"
      :class="item.role === 'user' ? 'items-end' : 'items-start'"
    >
      <span class="text-muted-foreground mb-1 text-xs leading-4">
        {{ item.role === 'user' ? '我' : 'AI 助手' }}
      </span>
      <div
        class="max-w-full rounded-lg px-3 py-2 text-sm leading-6 break-words"
        :class="
          item.role === 'user'
            ? 'bg-primary text-white'
            : 'bg-accent text-default'
        "
      >
        <!-- 用户消息编辑态 -->
        <div v-if="editing" class="w-[min(60vw,520px)]">
          <TextArea
            ref="editRef"
            v-model:value="editDraft"
            :auto-size="{ minRows: 2, maxRows: 6 }"
            @keydown.enter.exact="handleEditEnter"
          />
          <div class="mt-2 flex justify-end gap-2">
            <Button size="small" @click="cancelEdit">
              <template #icon><CloseOutlined /></template>
              取消
            </Button>
            <Button size="small" type="primary" @click="submitEdit">
              <template #icon><SendOutlined /></template>
              保存并重发
            </Button>
          </div>
        </div>

        <template v-else>
          <!-- 思考过程：独立折叠区，不混入正文；流式且尚无正文时默认展开 -->
          <div
            v-if="item.role === 'assistant' && item.reasoning"
            class="border-border bg-background text-muted-foreground mb-2 w-full rounded border text-xs"
          >
            <button
              class="hover:text-foreground flex w-full cursor-pointer items-center gap-1 px-2 py-1 text-left select-none"
              type="button"
              :aria-expanded="reasoningOpen"
              @click="toggleReasoning"
            >
              <DownOutlined v-if="reasoningOpen" />
              <RightOutlined v-else />
              思考过程
              <span v-if="streaming && !item.content">（思考中…）</span>
            </button>
            <div
              v-if="reasoningOpen"
              class="border-border max-h-60 overflow-y-auto border-t px-2 py-1.5 leading-5 break-words whitespace-pre-wrap"
            >
              {{ item.reasoning }}
            </div>
          </div>
          <div v-if="item.role === 'user'" class="whitespace-pre-wrap">
            {{ item.content }}
          </div>
          <!-- 附件回显：历史与实时气泡共用（只展示元数据，不加载字节） -->
          <div
            v-if="item.role === 'user' && item.attachments?.length"
            class="mt-1 flex flex-wrap justify-end gap-1"
          >
            <template
              v-for="file of item.attachments"
              :key="`${file.kind}-${file.ossId}`"
            >
              <Image
                v-if="file.kind === 'image' && attachmentUrl?.(file.ossId)"
                :src="attachmentUrl?.(file.ossId)"
                :width="96"
                class="rounded border"
              />
              <Tag
                v-else
                :color="file.kind === 'image' ? 'blue' : 'default'"
                class="max-w-[200px] truncate"
              >
                <template #icon>
                  <FileImageOutlined v-if="file.kind === 'image'" />
                  <FileTextOutlined v-else />
                </template>
                {{ file.name || '附件' }}
              </Tag>
            </template>
          </div>
          <!-- 只有助手消息走 Markdown；用户消息是纯文本，不能再渲染一次（否则同句重复两行） -->
          <ChatMarkdown
            v-if="item.role === 'assistant'"
            :citations="item.citations"
            :content="
              item.content ||
              (item.error || item.reasoning || item.stopped ? '' : '…')
            "
            :streaming="streaming"
            @citation-click="focusCitationCard"
            @citation-detail="openCitationDetail"
          />
          <Tag v-if="item.stopped" class="mt-1">已停止生成</Tag>
          <div v-if="item.retrievalPhase === 'no_hit'" class="mt-2">
            <Tag color="orange">
              <template #icon><ExclamationCircleOutlined /></template>
              知识库未命中 · 无召回回答
            </Tag>
          </div>
        </template>

        <div v-if="item.error" class="mt-2">
          <Alert :message="item.error" show-icon type="error" />
          <Button
            v-if="canRegenerate"
            class="mt-2"
            :disabled="streaming"
            size="small"
            @click="emit('regenerate')"
          >
            <template #icon><ReloadOutlined /></template>
            重试
          </Button>
        </div>
      </div>

      <ChatCitations
        v-if="item.role === 'assistant' && item.citations?.length"
        ref="citationsRef"
        :citations="item.citations"
        @locate="flashCiteInAnswer"
        @open="(citation) => emit('openCitation', citation)"
      />

      <!-- 操作条：hover / 键盘聚焦时出现；流式中不打断 -->
      <div
        v-if="!editing && (item.content || item.stopped)"
        class="mt-1 flex gap-2 text-xs opacity-0 transition-opacity group-focus-within:opacity-100 group-hover:opacity-100"
      >
        <Button
          size="small"
          type="link"
          :disabled="!item.content"
          @click="copyContent"
        >
          <template #icon>
            <CheckOutlined v-if="copied" />
            <CopyOutlined v-else />
          </template>
          {{ copied ? '已复制' : copyFailed ? '复制失败' : '复制' }}
        </Button>
        <Button
          v-if="item.role === 'assistant' && canSaveDocument && item.content"
          :disabled="streaming"
          size="small"
          type="link"
          @click="emit('saveAsDocument')"
        >
          <template #icon><SaveOutlined /></template>
          保存为文档
        </Button>
        <Button
          v-if="item.role === 'assistant' && canRegenerate"
          :disabled="streaming"
          size="small"
          type="link"
          @click="emit('regenerate')"
        >
          <template #icon><ReloadOutlined /></template>
          重新生成
        </Button>
        <Button
          v-if="item.role === 'user' && editable"
          :disabled="streaming"
          size="small"
          type="link"
          @click="startEdit"
        >
          <template #icon><EditOutlined /></template>
          编辑
        </Button>
      </div>
    </div>
    <span
      v-if="item.role === 'user'"
      aria-hidden="true"
      class="bg-accent text-foreground mt-6 flex size-7 shrink-0 items-center justify-center rounded-full text-sm"
    >
      <UserOutlined />
    </span>
  </div>
</template>

<style scoped>
/* 来源编号回跳正文时，短暂高亮对应角标 */
:deep(.mud-md-cite.mud-cite-flash) {
  background-color: hsl(var(--primary) / 20%);
  border-radius: 3px;
  box-shadow: 0 0 0 2px hsl(var(--primary) / 20%);
  transition: background-color 0.2s;
}
</style>
