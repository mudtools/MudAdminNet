<script setup lang="ts">
import type { AiAgentOption, AiChatId, AiRuntimeInfo } from '@mud/contracts/ai';

import { computed } from 'vue';

import {
  ClearOutlined,
  HistoryOutlined,
  InfoCircleOutlined,
  MoreOutlined,
  RobotOutlined,
  UndoOutlined,
  WarningOutlined,
} from '@antdv-next/icons';
import { Button, Popover, Select, Tag } from 'antdv-next';

/**
 * 对话头部（PRD-08 §6.1 信息分层）：
 * - 主行：作用域图标 + 标题 + 状态标签（仅检索本库 / 已降级），右侧只放低频入口；
 * - 操作行：智能体与模型选择、窄屏「历史」按钮；
 * - 次级：上下文条数、活跃窗口、工具数收进「详情」Popover，默认不可见；
 * - 危险操作：清空对话收进「更多」菜单，二次确认由调用方负责。
 */
const props = withDefaults(
  defineProps<{
    activeModelKey: string;
    agentOptions: AiAgentOption[];
    /** 是否有模型治理权限：工具数属运维信息，仅管理端可见 */
    canManageModels?: boolean;
    config?: AiRuntimeInfo;
    degradedFrom: string;
    /** 是否提供窄屏历史入口（嵌入式面板无侧栏时不展示） */
    historyEnabled?: boolean;
    messageCount: number;
    modelOptions: { label: string; value: string }[];
    /** 库内问答锁定作用域时展示当前库名，并隐藏智能体下拉 */
    scopeName?: string;
    selectedAgentId: AiChatId | null;
    selectedModelKey?: string;
    showAgentSelect?: boolean;
    streaming: boolean;
  }>(),
  {
    canManageModels: false,
    historyEnabled: false,
    scopeName: '',
    showAgentSelect: true,
  },
);

const emit = defineEmits<{
  clear: [];
  openHistory: [];
  revokeConsent: [];
  switchAgent: [id: AiChatId | null];
  switchModel: [key: string];
}>();

const modelLabel = computed(() => {
  const key = props.activeModelKey;
  if (!key) {
    return '';
  }
  return (
    props.config?.models.find((item) => item.modelKey === key)?.displayName ??
    key
  );
});

const selectedModel = computed(() =>
  props.config?.models.find((item) => item.modelKey === props.selectedModelKey),
);

const agentSelectOptions = computed(() =>
  props.agentOptions.map((item) => ({
    label: item.isBuiltIn ? `${item.name}（内置）` : item.name,
    value: item.agentId,
  })),
);

const clearDisabled = computed(
  () => props.streaming || props.messageCount === 0,
);
</script>

<template>
  <div
    class="bg-card border-border flex shrink-0 flex-col gap-2 rounded-lg border px-4 py-2"
  >
    <!-- 主行：作用域 + 标题 + 状态标签 + 低频入口 -->
    <div class="flex min-w-0 flex-wrap items-center gap-2">
      <span class="flex min-w-0 items-center gap-1.5 text-base font-medium">
        <RobotOutlined class="text-primary shrink-0" />
        <span class="truncate">
          {{ scopeName ? `向「${scopeName}」提问` : 'AI 助手' }}
        </span>
      </span>
      <Tag v-if="scopeName" class="m-0" color="blue">仅检索本库</Tag>
      <Tag v-if="degradedFrom" class="m-0" color="orange">
        <template #icon><WarningOutlined /></template>
        已降级到 {{ modelLabel }}
      </Tag>

      <div class="ml-auto flex shrink-0 items-center gap-1">
        <Button
          v-if="historyEnabled"
          class="lg:hidden"
          size="small"
          type="text"
          aria-label="历史会话"
          @click="emit('openHistory')"
        >
          <template #icon><HistoryOutlined /></template>
          历史
        </Button>
        <Popover placement="bottomRight" trigger="click">
          <Button size="small" type="text" aria-label="对话详情">
            <template #icon><InfoCircleOutlined /></template>
            详情
          </Button>
          <template #content>
            <div class="flex w-56 flex-col gap-1 text-xs">
              <div class="flex justify-between gap-3">
                <span class="text-muted-foreground">上下文最多</span>
                <span>{{ config?.maxMessages ?? '—' }} 条消息</span>
              </div>
              <div
                v-if="config?.sessionTtlMinutes"
                class="flex justify-between gap-3"
              >
                <span class="text-muted-foreground">活跃窗口</span>
                <span>{{ config.sessionTtlMinutes }} 分钟</span>
              </div>
              <div v-if="canManageModels" class="flex justify-between gap-3">
                <span class="text-muted-foreground">可用工具</span>
                <span>{{ config?.tools.length ?? 0 }} 个</span>
              </div>
              <div class="flex justify-between gap-3">
                <span class="text-muted-foreground">当前模型</span>
                <span>{{
                  selectedModel?.displayName ?? modelLabel ?? '—'
                }}</span>
              </div>
              <div v-if="selectedModel" class="flex justify-between gap-3">
                <span class="text-muted-foreground">模型能力</span>
                <span>
                  {{ selectedModel.supportsVision ? '支持图片' : '纯文本' }} ·
                  {{
                    selectedModel.supportsTools ? '可调用工具' : '不调用工具'
                  }}
                </span>
              </div>
              <Button
                v-if="
                  config?.attachmentRequireConsent && config.attachmentConsented
                "
                class="mt-1 self-start"
                size="small"
                type="link"
                @click="emit('revokeConsent')"
              >
                <template #icon><UndoOutlined /></template>
                撤回附件同意
              </Button>
            </div>
          </template>
        </Popover>
        <Popover placement="bottomRight" trigger="click">
          <Button size="small" type="text" aria-label="更多操作">
            <template #icon><MoreOutlined /></template>
          </Button>
          <template #content>
            <Button
              danger
              :disabled="clearDisabled"
              size="small"
              type="text"
              @click="emit('clear')"
            >
              <template #icon><ClearOutlined /></template>
              清空对话
            </Button>
          </template>
        </Popover>
      </div>
    </div>

    <!-- 操作行：智能体 / 模型（窄屏历史入口已在主行右侧） -->
    <div class="flex min-w-0 flex-wrap items-center gap-2">
      <Select
        v-if="showAgentSelect && agentOptions.length > 0"
        :disabled="streaming"
        :options="agentSelectOptions"
        :value="selectedAgentId"
        aria-label="切换智能体"
        class="chat-header__agent w-44"
        @change="
          (value) => emit('switchAgent', (value ?? null) as AiChatId | null)
        "
      />
      <Select
        :disabled="streaming || modelOptions.length === 0"
        :options="modelOptions"
        :value="selectedModelKey"
        aria-label="切换模型"
        class="chat-header__model w-56"
        @change="(value) => emit('switchModel', value as string)"
      />
      <Tag v-if="selectedModel && !selectedModel.supportsTools" color="orange">
        <template #icon><WarningOutlined /></template>
        当前模型不调用工具
      </Tag>
    </div>
  </div>
</template>
