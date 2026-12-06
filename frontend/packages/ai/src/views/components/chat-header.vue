<script setup lang="ts">
import type { AiAgentOption, AiChatId, AiRuntimeInfo } from '@mud/contracts/ai';

import type { VNode } from 'vue';

import { computed, defineComponent, h } from 'vue';

import {
  ApiOutlined,
  ClearOutlined,
  PictureOutlined,
  RobotOutlined,
  ToolOutlined,
  UndoOutlined,
  WarningOutlined,
} from '@antdv-next/icons';
import { Button, Select, Tag } from 'antdv-next';

const props = withDefaults(
  defineProps<{
    activeModelKey: string;
    agentOptions: AiAgentOption[];
    config?: AiRuntimeInfo;
    degradedFrom: string;
    messageCount: number;
    modelOptions: { label: string; value: string }[];
    /** 渲染供应商品牌图标（各端注入）；未注入时回退通用图标 */
    renderModelIcon?: (provider?: null | string) => VNode;
    /** 库内问答锁定作用域时展示当前库名，并隐藏智能体下拉 */
    scopeName?: string;
    selectedAgentId: AiChatId | null;
    selectedModelKey?: string;
    showAgentSelect?: boolean;
    streaming: boolean;
  }>(),
  { scopeName: '', showAgentSelect: true },
);

const emit = defineEmits<{
  clear: [];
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

/** 模型供应商图标：优先用平台注入的品牌图标渲染，未注入时回退通用机器人图标 */
const ModelIcon = defineComponent({
  props: {
    provider: { default: undefined, type: String },
  },
  setup(modelProps) {
    return () =>
      props.renderModelIcon?.(modelProps.provider) ?? h(RobotOutlined);
  },
});

/** 按模型标识从运行时配置反查供应商（选项数据无需额外携带 provider） */
function modelProvider(modelKey: unknown): string | undefined {
  if (typeof modelKey !== 'string') {
    return undefined;
  }
  return (
    props.config?.models.find((item) => item.modelKey === modelKey)?.provider ??
    undefined
  );
}

const agentSelectOptions = computed(() =>
  props.agentOptions.map((item) => ({
    label: item.isBuiltIn ? `${item.name}（内置）` : item.name,
    value: item.agentId,
  })),
);
</script>

<template>
  <div
    class="bg-card border-border flex shrink-0 flex-col gap-2 rounded-lg border px-4 py-3"
  >
    <div class="flex flex-wrap items-center justify-between gap-3">
      <div class="flex min-w-0 flex-wrap items-center gap-2">
        <span class="flex items-center gap-1.5 text-base font-medium">
          <RobotOutlined class="text-primary" />
          {{ scopeName ? `向「${scopeName}」提问` : 'AI 助手' }}
        </span>
        <Tag v-if="scopeName" color="blue">仅检索本库</Tag>
        <Tag
          v-if="selectedModel && !selectedModel.supportsTools"
          color="orange"
        >
          <template #icon><ToolOutlined /></template>
          当前模型不调用工具
        </Tag>
        <Tag v-if="config?.tools.length">
          <template #icon><ApiOutlined /></template>
          {{ config.tools.length }} 个工具
        </Tag>
        <Tag v-if="selectedModel?.supportsVision" color="blue">
          <template #icon><PictureOutlined /></template>
          支持图片
        </Tag>
        <span
          v-if="config?.maxMessages"
          class="text-muted-foreground text-xs whitespace-nowrap"
        >
          上下文最多 {{ config.maxMessages }} 条消息
        </span>
      </div>
      <div class="ml-auto flex shrink-0 flex-wrap items-center gap-2">
        <span
          v-if="config?.sessionTtlMinutes"
          class="text-muted-foreground text-xs whitespace-nowrap"
          :title="`上下文活跃 ${config.sessionTtlMinutes} 分钟后自动开始新上下文`"
        >
          活跃窗口 {{ config.sessionTtlMinutes }} 分钟
        </span>
        <Button
          v-if="config?.attachmentRequireConsent && config.attachmentConsented"
          size="small"
          type="link"
          @click="emit('revokeConsent')"
        >
          <template #icon><UndoOutlined /></template>
          撤回附件同意
        </Button>
        <Button
          :disabled="streaming || messageCount === 0"
          @click="emit('clear')"
        >
          <template #icon><ClearOutlined /></template>
          清空对话
        </Button>
        <Select
          v-if="showAgentSelect && agentOptions.length > 0"
          :disabled="streaming"
          :options="agentSelectOptions"
          :value="selectedAgentId"
          class="w-44"
          @change="
            (value) => emit('switchAgent', (value ?? null) as AiChatId | null)
          "
        />
        <Select
          :disabled="streaming || modelOptions.length === 0"
          :options="modelOptions"
          :value="selectedModelKey"
          class="w-100"
          @change="(value) => emit('switchModel', value as string)"
        >
          <template #prefix>
            <ModelIcon
              v-if="selectedModelKey"
              class="size-4 shrink-0"
              :provider="selectedModel?.provider ?? undefined"
            />
          </template>
          <template #optionRender="{ option }">
            <div class="flex items-center gap-2">
              <ModelIcon
                class="size-4 shrink-0"
                :provider="modelProvider(option.value)"
              />
              <span class="truncate">{{ option.label }}</span>
            </div>
          </template>
        </Select>
      </div>
    </div>
    <div
      v-if="degradedFrom"
      class="flex items-center gap-1 text-xs text-orange-500"
    >
      <WarningOutlined />
      <span>模型调用失败，已降级到 {{ modelLabel }}</span>
    </div>
  </div>
</template>
