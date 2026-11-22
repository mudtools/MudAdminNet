<script setup lang="ts">
import type { AiRuntimeInfo } from '@/api/ai/chat/model';

import {
  computed,
  defineAsyncComponent,
  nextTick,
  onMounted,
  ref,
  watch,
} from 'vue';
import { useRouter } from 'vue-router';

import { getAiConfig } from '@/api/ai/chat';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { Alert, Button, Empty, Select, Spin, Tag, TextArea } from 'antdv-next';

import { useAiChat } from './hooks/use-ai-chat';

import '@antdv-next/x-markdown/themes/index.css';
import '@antdv-next/x-markdown/themes/light.css';
import '@antdv-next/x-markdown/themes/dark.css';

const XMarkdown = defineAsyncComponent(async () => {
  const mod = await import('@antdv-next/x-markdown');
  return mod.XMarkdown;
});

const config = ref<AiRuntimeInfo>();
const configLoading = ref(true);
const configError = ref('');
const draft = ref('');
const scrollRef = ref<HTMLElement>();
/** 用户上滚后暂停自动跟随，回到底部附近再恢复（docs v2.0 §4.3） */
const autoFollow = ref(true);

const {
  messages,
  streaming,
  sessionId,
  modelKey,
  error,
  degradedFrom,
  activeModelKey,
  send,
  stop,
  clear,
  setModel,
  switchModel,
  regenerate,
} = useAiChat();

const enabled = computed(() => config.value?.enabled === true);
const markdownClass = computed(() =>
  document.documentElement.classList.contains('dark')
    ? 'x-markdown-dark'
    : 'x-markdown-light',
);

/** 模型下拉：后端按"默认项优先"返回，默认项带（默认）后缀便于识别 */
const modelOptions = computed(() =>
  (config.value?.models ?? []).map((item) => ({
    label: item.isDefault ? `${item.displayName}（默认）` : item.displayName,
    value: item.modelKey,
  })),
);

/** 选中项：本地已选 > 用户上次选择 > 系统默认 > 列表首个（与后端"无默认时取首个启用项"一致） */
const selectedModelKey = computed(
  () =>
    modelKey.value ||
    config.value?.userDefaultModelKey ||
    config.value?.defaultModelKey ||
    config.value?.models[0]?.modelKey ||
    undefined,
);

/** 模型标识 → 展示名（降级提示用；找不到时回落标识本身） */
function modelLabel(key?: null | string) {
  if (!key) {
    return '';
  }
  return (
    config.value?.models.find((item) => item.modelKey === key)?.displayName ?? key
  );
}

/** 当前模型是否挂工具（不支持时提示，避免用户困惑于"为什么不查数据"） */
const currentModelSupportsTools = computed(() => {
  const current = config.value?.models.find(
    (item) => item.modelKey === selectedModelKey.value,
  );
  return current?.supportsTools !== false;
});

/**
 * 「AI 模型配置」是隐藏菜单（与「文件配置管理」同款），侧边栏没有入口，
 * 因此引导态给有权限的人一个直达按钮，否则只能靠手输 URL（docs §6.3）。
 */
const router = useRouter();
const { hasAccessByCodes } = useAccess();
const canManageModels = computed(() => hasAccessByCodes(['ai:model:list']));

function goModelConfig() {
  router.push('/system/ai-model');
}

async function loadConfig() {
  configLoading.value = true;
  configError.value = '';
  try {
    config.value = await getAiConfig();
    if (!modelKey.value) {
      // 初始选中：用户上次选择 > 系统默认 > 首个启用项
      setModel(
        config.value?.userDefaultModelKey ??
          config.value?.defaultModelKey ??
          config.value?.models[0]?.modelKey ??
          '',
      );
    }
  } catch (caught) {
    configError.value =
      caught instanceof Error ? caught.message : 'AI 能力信息加载失败';
  } finally {
    configLoading.value = false;
  }
}

/** 切换模型 = 开始新会话（服务端快照与本地消息一起清空） */
function handleModelChange(value: string) {
  if (!value || value === selectedModelKey.value) {
    return;
  }
  window.modal.confirm({
    title: '切换模型',
    content: '切换模型后将开始新会话，当前对话上下文会清空，是否继续？',
    okText: '切换',
    cancelText: '取消',
    onOk: async () => {
      await switchModel(value);
    },
  });
}

async function scrollToBottom() {
  await nextTick();
  const el = scrollRef.value;
  if (el) {
    el.scrollTop = el.scrollHeight;
  }
}

/** 距底部 40px 内视为"跟随中"，用户上滚即暂停自动跟随 */
function handleScroll() {
  const el = scrollRef.value;
  if (!el) {
    return;
  }
  autoFollow.value = el.scrollHeight - el.scrollTop - el.clientHeight < 40;
}

async function handleSend() {
  const text = draft.value;
  if (!text.trim() || streaming.value) {
    return;
  }
  draft.value = '';
  autoFollow.value = true;
  await scrollToBottom();
  const delivered = await send(text);
  if (!delivered) {
    // 限流 / AI 未启用：首字都没产出，把输入还原，避免用户重打
    draft.value = text;
    return;
  }
  if (autoFollow.value) {
    void scrollToBottom();
  }
}

function handleKeydown(event: KeyboardEvent) {
  if (event.shiftKey) {
    return;
  }
  event.preventDefault();
  void handleSend();
}

async function handleClear() {
  await clear();
  autoFollow.value = true;
}

onMounted(loadConfig);

// 流式输出期间跟随到底部（用户上滚后暂停，回到底部附近自动恢复）
watch(
  () => [messages.value.length, messages.value.at(-1)?.content],
  () => {
    if (streaming.value && autoFollow.value) {
      void scrollToBottom();
    }
  },
);
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div class="flex items-center justify-between">
        <div class="flex items-center gap-2">
          <span class="text-[16px] font-medium">AI 助手</span>
          <Select
            v-if="enabled && modelOptions.length"
            :disabled="streaming"
            :options="modelOptions"
            :value="selectedModelKey"
            class="min-w-[180px]"
            size="small"
            @change="handleModelChange"
          />
          <Tag v-if="config?.multiAgent" color="purple">多智能体</Tag>
          <Tag v-if="enabled && !currentModelSupportsTools" color="orange">
            该模型不支持工具调用
          </Tag>
          <!-- 降级必须显式可见：用户不能"以为在用 A 模型，其实用的是 B" -->
          <Tag v-if="degradedFrom" color="red">
            已降级至 {{ modelLabel(activeModelKey) }}（原
            {{ modelLabel(degradedFrom) }} 不可用）
          </Tag>
        </div>
        <div class="flex items-center gap-2">
          <span
            v-if="config?.sessionTtlMinutes"
            class="text-muted-foreground text-xs"
          >
            会话最长保留 {{ config.sessionTtlMinutes }} 分钟
          </span>
          <Button
            :disabled="streaming || messages.length === 0"
            @click="handleClear"
          >
            清空会话
          </Button>
        </div>
      </div>

      <Spin :spinning="configLoading" size="large">
        <div v-if="configError" class="py-10">
          <Alert type="error" :message="configError" show-icon>
            <template #action>
              <Button size="small" @click="loadConfig">重试</Button>
            </template>
          </Alert>
        </div>

        <div
          v-else-if="!enabled"
          class="flex h-full items-center justify-center py-16"
        >
          <Empty description="AI 助手暂未就绪">
            <div
              class="text-muted-foreground mt-2 max-w-[560px] text-sm leading-6"
            >
              <div>当前没有可用的 AI 模型。</div>
              <div>请联系管理员在「AI 模型配置」中添加并启用模型，</div>
              <div>启用后刷新本页即可使用。</div>
            </div>
            <Button
              v-if="canManageModels"
              class="mt-3"
              type="primary"
              @click="goModelConfig"
            >
              前往 AI 模型配置
            </Button>
          </Empty>
        </div>

        <div v-else class="flex h-full min-h-0 flex-col gap-3">
          <div
            ref="scrollRef"
            class="bg-card min-h-0 flex-1 overflow-y-auto rounded-lg p-4"
            @scroll.passive="handleScroll"
          >
            <div v-if="messages.length === 0" class="py-16">
              <Empty description="开始一段对话吧">
                <div
                  v-if="config?.tools.length"
                  class="mt-2 flex flex-wrap justify-center gap-1"
                >
                  <Tag v-for="tool of config.tools" :key="tool">{{ tool }}</Tag>
                </div>
              </Empty>
            </div>

            <div v-else class="flex flex-col gap-4">
              <div
                v-for="item of messages"
                :key="item.id"
                class="flex gap-3"
                :class="item.role === 'user' ? 'justify-end' : 'justify-start'"
              >
                <div
                  class="max-w-[78%] rounded-lg px-3 py-2 text-sm leading-6 break-words"
                  :class="
                    item.role === 'user'
                      ? 'bg-primary text-white'
                      : 'bg-accent text-default'
                  "
                >
                  <div v-if="item.role === 'user'" class="whitespace-pre-wrap">
                    {{ item.content }}
                  </div>
                  <XMarkdown
                    v-else
                    :content="item.content || (item.error ? '' : '…')"
                    :class="markdownClass"
                  />
                  <div v-if="item.error" class="mt-2">
                    <Alert type="error" :message="item.error" show-icon />
                    <Button
                      class="mt-2"
                      size="small"
                      :disabled="streaming"
                      @click="regenerate"
                    >
                      重试
                    </Button>
                  </div>
                </div>
              </div>
            </div>
          </div>

          <div v-if="error && !streaming" class="text-xs text-red-500">
            {{ error }}
          </div>

          <div class="bg-card rounded-lg p-3">
            <TextArea
              v-model:value="draft"
              :auto-size="{ minRows: 2, maxRows: 6 }"
              :disabled="streaming"
              placeholder="输入问题，Enter 发送，Shift+Enter 换行"
              @keydown.enter.exact.prevent="handleKeydown"
            />
            <div class="mt-2 flex items-center justify-between">
              <span class="text-muted-foreground text-xs">
                <template v-if="sessionId">会话已建立</template>
                <template v-else>首次发送将创建新会话</template>
              </span>
              <div class="flex items-center gap-2">
                <Button v-if="streaming" danger @click="stop">停止生成</Button>
                <Button
                  type="primary"
                  :disabled="streaming || !draft.trim()"
                  @click="handleSend"
                >
                  发送
                </Button>
              </div>
            </div>
          </div>
        </div>
      </Spin>
    </div>
  </Page>
</template>
