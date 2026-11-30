<script setup lang="ts">
import type { AiRuntimeInfo } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue';

import { Button, Dialog, Empty, Field, Icon, showToast } from '@/adapters/mobile-ui';
import PageHeader from '@/components/PageHeader.vue';
import { useRuntime } from '@/utils/inject';
import { createAiApi, useAiChat } from '@mud/core/ai';

/**
 * APP「AI 对话」页（docs/ai-dialog-multiclient-enhancement-plan.md §4.6 M4）。
 *
 * 与 PC 端共用 `@mud/core/ai` 的状态机（会话隔离、SSE 流式、限流/未启用降级、上下文重置），
 * 只换视图层：APP 不复用 `@mud/ai`（antdv），也不做 Markdown 渲染——纯文本气泡足够移动场景，
 * 且省掉 prismjs/x-markdown 体积。
 * 第一版只支持文本轮次：附件入口待移动端上传交互（相册/相机）单独设计后再开放。
 */
const API_BASE = import.meta.env.VITE_API_BASE_URL ?? '';

const runtime = useRuntime();
const api = createAiApi(runtime.http);

const chat = useAiChat({
  api,
  streamUrl: `${API_BASE}/ai/chat/stream`,
  getAccessToken: () => runtime.session.accessToken,
  getClientId: () => runtime.clientId,
  onUnauthorized: () => runtime.handleUnauthorized(),
});

const config = ref<AiRuntimeInfo>();
const configLoading = ref(true);
const configError = ref('');
const draft = ref('');
const scrollRef = ref<HTMLElement>();

const enabled = computed(() => config.value?.enabled === true);
const agents = computed(() => config.value?.agents ?? []);
const currentAgent = computed(() =>
  agents.value.find((item) => String(item.agentId) === String(chat.agentId.value)),
);
const canSend = computed(
  () => enabled.value && !chat.streaming.value && draft.value.trim().length > 0,
);

async function scrollToBottom() {
  await nextTick();
  const el = scrollRef.value;
  if (el) {
    el.scrollTop = el.scrollHeight;
  }
}

async function loadConfig() {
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
  } catch (error) {
    configError.value =
      error instanceof Error ? error.message : 'AI 能力信息加载失败';
  } finally {
    configLoading.value = false;
  }
}

/** 切换智能体会清空当前上下文，必须二次确认（与 PC 端同一语义） */
async function selectAgent(agentId: number | string) {
  if (String(agentId) === String(chat.agentId.value)) {
    return;
  }
  try {
    await Dialog.confirm({
      message: '切换智能体后将清空当前对话，是否继续？',
      title: '切换智能体',
    });
  } catch {
    return;
  }
  await chat.switchAgent(agentId);
  await scrollToBottom();
}

async function handleSend() {
  const text = draft.value.trim();
  if (!text || chat.streaming.value) {
    return;
  }
  draft.value = '';
  await scrollToBottom();
  const delivered = await chat.send(text);
  if (!delivered) {
    // 首字未产出（限流/未启用）：还原输入，避免用户重打
    draft.value = text;
  }
  await scrollToBottom();
}

async function handleQuickSend(text: string) {
  if (chat.streaming.value) {
    return;
  }
  draft.value = text;
  await handleSend();
}

async function handleNewSession() {
  await chat.clear();
  draft.value = '';
}

function copyText(bubble: AiChatBubble) {
  void navigator.clipboard
    ?.writeText(bubble.content)
    .then(() => showToast('已复制'))
    .catch(() => showToast('复制失败'));
}

onMounted(async () => {
  await loadConfig();
  await scrollToBottom();
});

// 离开页面中止在途流，避免后台继续消耗 token
onBeforeUnmount(chat.stop);
</script>

<template>
  <div class="ai-page">
    <PageHeader back title="AI 对话" />

    <div v-if="configLoading" class="ai-state">
      <Icon name="loading" />
      <span>正在加载…</span>
    </div>

    <div v-else-if="configError" class="ai-state">
      <span>{{ configError }}</span>
      <Button size="small" type="primary" @click="loadConfig">重试</Button>
    </div>

    <div v-else-if="!enabled" class="ai-state">
      <Empty description="AI 助手暂未就绪" />
      <span class="ai-hint">请联系管理员在「AI 模型配置」中添加并启用模型。</span>
    </div>

    <template v-else>
      <div v-if="agents.length > 1" class="ai-agents">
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

      <div ref="scrollRef" class="ai-messages">
        <div v-if="chat.messages.value.length === 0" class="ai-welcome">
          <Icon name="chat-o" size="40" />
          <p class="ai-welcome__title">
            {{ currentAgent?.basic?.openScript || '你好，有什么可以帮你？' }}
          </p>
          <div v-if="currentAgent?.basic?.openQuestions?.length" class="ai-quick">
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
          <div class="ai-bubble__body" @dblclick="copyText(bubble)">
            {{ bubble.content }}<span v-if="!bubble.content" class="ai-typing">▍</span>
          </div>
          <div v-if="bubble.citations?.length" class="ai-citations">
            <span
              v-for="citation in bubble.citations"
              :key="citation.chunkId"
              class="ai-citation"
            >
              引用：{{ citation.fileName }}
            </span>
          </div>
        </div>
      </div>

      <div v-if="chat.notice.value" class="ai-notice">{{ chat.notice.value }}</div>
      <div v-if="chat.error.value" class="ai-notice ai-notice--error">
        {{ chat.error.value }}
      </div>

      <div v-if="chat.recommendedQuestions.value.length && !chat.streaming.value" class="ai-quick ai-quick--bottom">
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

      <div class="ai-composer">
        <Field
          v-model="draft"
          :disabled="chat.streaming.value"
          :rows="1"
          autosize
          class="ai-composer__field"
          maxlength="8000"
          placeholder="输入你的问题…"
          type="textarea"
          @keyup.enter.exact.prevent="handleSend"
        />
        <Button
          v-if="chat.streaming.value"
          class="ai-composer__btn"
          size="small"
          @click="chat.stop"
        >
          停止
        </Button>
        <Button
          v-else
          :disabled="!canSend"
          class="ai-composer__btn"
          size="small"
          type="primary"
          @click="handleSend"
        >
          发送
        </Button>
      </div>

      <button class="ai-new" type="button" @click="handleNewSession">
        <Icon name="replay" size="14" /> 新会话
      </button>
    </template>
  </div>
</template>

<style scoped>
.ai-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  background: var(--van-background-2, #f7f8fa);
}

.ai-state {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 10px;
  align-items: center;
  justify-content: center;
  padding: 24px;
  color: var(--van-text-color-2, #969799);
}

.ai-hint {
  font-size: 12px;
}

.ai-agents {
  display: flex;
  gap: 8px;
  padding: 8px 12px 0;
  overflow-x: auto;
}

.ai-agent-chip {
  flex: 0 0 auto;
  padding: 4px 12px;
  font-size: 13px;
  color: var(--van-text-color-2, #646566);
  background: #fff;
  border: 1px solid var(--van-border-color, #ebedf0);
  border-radius: 999px;
}

.ai-agent-chip--active {
  color: var(--van-primary-color, #1989fa);
  border-color: var(--van-primary-color, #1989fa);
}

.ai-messages {
  flex: 1;
  padding: 12px;
  overflow-y: auto;
}

.ai-welcome {
  display: flex;
  flex-direction: column;
  gap: 10px;
  align-items: center;
  padding: 32px 12px;
  color: var(--van-text-color-2, #969799);
  text-align: center;
}

.ai-welcome__title {
  margin: 0;
  font-size: 14px;
  line-height: 1.6;
}

.ai-bubble {
  display: flex;
  flex-direction: column;
  margin-bottom: 12px;
}

.ai-bubble--user {
  align-items: flex-end;
}

.ai-bubble__body {
  max-width: 85%;
  padding: 10px 12px;
  font-size: 14px;
  line-height: 1.6;
  word-break: break-all;
  white-space: pre-wrap;
  background: #fff;
  border-radius: 12px;
}

.ai-bubble--user .ai-bubble__body {
  color: #fff;
  background: var(--van-primary-color, #1989fa);
}

.ai-typing {
  opacity: 0.5;
}

.ai-citations {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-top: 4px;
}

.ai-citation {
  padding: 2px 8px;
  font-size: 11px;
  color: var(--van-text-color-2, #969799);
  background: rgb(25 137 250 / 8%);
  border-radius: 4px;
}

.ai-notice {
  padding: 8px 10px;
  margin: 0 12px 8px;
  font-size: 12px;
  color: var(--van-text-color-2, #969799);
  background: #fff;
  border-radius: 8px;
}

.ai-notice--error {
  color: var(--van-danger-color, #ee0a24);
}

.ai-quick {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  justify-content: center;
  margin-top: 4px;
}

.ai-quick--bottom {
  justify-content: flex-start;
  padding: 0 12px 8px;
}

.ai-quick__item {
  padding: 6px 10px;
  font-size: 12px;
  color: var(--van-primary-color, #1989fa);
  background: #fff;
  border: 1px solid rgb(25 137 250 / 24%);
  border-radius: 8px;
}

.ai-composer {
  display: flex;
  gap: 8px;
  align-items: flex-end;
  padding: 8px 12px calc(8px + env(safe-area-inset-bottom));
  background: #fff;
}

.ai-composer__field {
  flex: 1;
  padding: 6px 10px;
  background: var(--van-background-2, #f7f8fa);
  border-radius: 10px;
}

.ai-composer__btn {
  flex: 0 0 auto;
  margin-bottom: 4px;
}

.ai-new {
  display: flex;
  gap: 4px;
  align-items: center;
  justify-content: center;
  width: 100%;
  padding: 6px 0 calc(6px + env(safe-area-inset-bottom));
  font-size: 12px;
  color: var(--van-text-color-3, #c8c9cc);
  background: #fff;
  border: none;
}
</style>
