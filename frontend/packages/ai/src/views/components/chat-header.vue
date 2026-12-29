<script setup lang="ts">
import type {
  AiAgentModelParameters,
  AiAgentOption,
  AiChatId,
  AiRuntimeInfo,
  AiSamplingOverride,
} from '@mud/contracts/ai';

import { computed, h } from 'vue';

import {
  ApiOutlined,
  ClearOutlined,
  HistoryOutlined,
  InfoCircleOutlined,
  LockOutlined,
  MoreOutlined,
  RobotOutlined,
  UndoOutlined,
  WarningOutlined,
} from '@antdv-next/icons';
import { IconifyIcon } from '@mud/ui/icons';
import { Button, Popover, Select, Tag } from 'antdv-next';

import SamplingOverridePopover from './sampling-override-popover.vue';

/**
 * 对话头部（信息分层）：
 * - 单行：作用域图标 + 标题 + 状态标签（仅检索本库 / 已降级）+ 智能体与模型选择
 *   + 右侧低频入口（窄屏「历史」/「详情」/「更多」），窄屏自动换行；
 * - 次级：上下文条数、活跃窗口、工具数、今日额度收进「详情」Popover，默认不可见；
 *   头部同时常驻额度标签——受限橙色警示、不限中性展示，额度不可用时不出现；
 * - 调试入口：参数调试仅在平台注入 debugSampling（管理端）时出现在右侧；
 * - 危险操作：清空对话收进「更多」菜单，二次确认由调用方负责。
 */
const props = withDefaults(
  defineProps<{
    activeModelKey: string;
    /** 当前智能体绑定的模型（PRD DES-01 覆盖显性化；无智能体作用域时不传） */
    agentModelKey?: null | string;
    agentOptions: AiAgentOption[];
    /** 是否有模型治理权限：工具数属运维信息，仅管理端可见 */
    canManageModels?: boolean;
    /** 预览紧凑模式：单行弹性模型下拉，隐藏装饰光斑、详情/额度/参数调试入口 */
    compact?: boolean;
    config?: AiRuntimeInfo;
    /** 参数调试仅管理端注入，默认不出现在头部 */
    debugSampling?: boolean;
    degradedFrom: string;
    /** 服务端回显的本轮生效采样参数，供参数调试面板核对覆盖是否被采纳 */
    effectiveParameters?: AiAgentModelParameters | null;
    /** 是否提供窄屏历史入口（嵌入式面板无侧栏时不展示） */
    historyEnabled?: boolean;
    messageCount: number;
    /** 当前智能体已锁定模型：禁用模型切换（PRD DES-04） */
    modelLocked?: boolean;
    modelOptions: { disabled?: boolean; label: string; value: string }[];
    /** 平台格式化后的今日额度文案；空串表示额度不可用（请求失败/平台未提供） */
    quotaHint?: string;
    /** 今日额度受限：橙色警示标签；false 时以中性标签展示（含「不限」） */
    quotaLimited?: boolean;
    /** 库内问答锁定作用域时展示当前库名，并隐藏智能体下拉 */
    scopeName?: string;
    selectedAgentId: AiChatId | null;
    selectedModelKey?: string;
    showAgentSelect?: boolean;
    streaming: boolean;
  }>(),
  {
    agentModelKey: null,
    canManageModels: false,
    compact: false,
    debugSampling: false,
    effectiveParameters: null,
    historyEnabled: false,
    modelLocked: false,
    quotaHint: '',
    quotaLimited: false,
    scopeName: '',
    showAgentSelect: true,
  },
);

const emit = defineEmits<{
  clear: [];
  openHistory: [];
  restoreModel: [];
  revokeConsent: [];
  samplingApply: [value: AiSamplingOverride | null];
  switchAgent: [id: AiChatId | null];
  switchModel: [key: string];
}>();

/** 未配置图标时的统一兜底（管理端卡片、首屏卡片墙、头部下拉共用同一口径） */
const DEFAULT_AGENT_ICON = 'lucide:bot';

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
    label: h('span', { class: 'inline-flex items-center gap-1.5' }, [
      h(IconifyIcon, {
        class: 'text-muted-foreground size-4 shrink-0',
        icon: item.icon || DEFAULT_AGENT_ICON,
      }),
      item.isBuiltIn ? `${item.name}（内置）` : item.name,
    ]),
    value: item.agentId,
  })),
);

/** 头部标题以智能体为主（PRD DES-02）：库内问答 > 当前智能体 > 默认编排兜底 */
const pageTitle = computed(() => {
  if (props.scopeName) {
    return `向「${props.scopeName}」提问`;
  }
  const agent = props.agentOptions.find(
    (item) => String(item.agentId) === String(props.selectedAgentId),
  );
  return (
    agent?.name ??
    (props.agentOptions.length === 0 ? '系统助手 · 默认编排' : 'AI 助手')
  );
});

/**
 * 覆盖态：当前选中 ≠ 智能体绑定模型（PRD DES-01）。
 * 标记与还原入口只在有智能体作用域时出现；锁定态由 modelLocked 表达。
 */
const modelOverridden = computed(
  () =>
    !!props.agentModelKey &&
    !!props.selectedModelKey &&
    String(props.selectedModelKey) !== String(props.agentModelKey),
);

const clearDisabled = computed(
  () => props.streaming || props.messageCount === 0,
);
</script>

<template>
  <div
    class="card-box relative shrink-0 overflow-hidden px-4 py-2"
    :class="compact ? 'px-2.5 py-1.5' : ''"
  >
    <!-- 背景装饰：与「AI 用量」页面板同一视觉语言，静态卡片上做轻量呼吸光斑 -->
    <div
      v-if="!compact"
      class="bg-primary/5 pointer-events-none absolute -top-14 right-1/4 size-40 animate-pulse rounded-full blur-2xl"
    ></div>
    <span
      v-if="!compact"
      class="icon-[lucide--sparkles] text-primary/5 pointer-events-none absolute -top-3 -right-2 size-24"
    ></span>
    <!-- 单行：作用域 + 标题 + 状态标签 + 智能体/模型下拉 + 低频入口；窄屏自动换行 -->
    <div class="relative flex min-w-0 flex-wrap items-center gap-2">
      <span
        v-if="!compact"
        class="flex min-w-0 items-center gap-2 text-base font-medium"
      >
        <span
          class="bg-primary/10 text-primary flex-center size-7 shrink-0 rounded-md"
        >
          <RobotOutlined />
        </span>
        <span class="truncate">{{ pageTitle }}</span>
      </span>
      <Tag v-if="scopeName" class="m-0" color="blue">仅检索本库</Tag>
      <Tag v-if="degradedFrom" class="m-0" color="orange">
        <template #icon><WarningOutlined /></template>
        已降级到 {{ modelLabel }}
      </Tag>
      <!-- 覆盖显性化（PRD DES-01）：选中模型 ≠ 智能体绑定时必须可见，并提供一键还原 -->
      <Tag v-if="modelOverridden" class="m-0" color="orange">
        <template #icon><WarningOutlined /></template>
        已切换模型
      </Tag>
      <Tag v-if="modelLocked" class="m-0" color="default">
        <template #icon><LockOutlined /></template>
        智能体已锁定模型
      </Tag>

      <Select
        v-if="showAgentSelect && agentOptions.length > 0"
        :disabled="streaming"
        :options="agentSelectOptions"
        :value="selectedAgentId"
        aria-label="切换智能体"
        class="chat-header__agent w-48"
        @change="
          (value) => emit('switchAgent', (value ?? null) as AiChatId | null)
        "
      />
      <Select
        :disabled="streaming || modelOptions.length === 0 || modelLocked"
        :options="modelOptions"
        :value="selectedModelKey"
        :aria-label="modelLocked ? '智能体已锁定模型' : '切换模型'"
        :class="
          compact
            ? 'chat-header__model min-w-0 flex-1'
            : 'chat-header__model w-56'
        "
        @change="(value) => emit('switchModel', value as string)"
      >
        <template #prefix>
          <ApiOutlined class="text-muted-foreground" />
        </template>
      </Select>
      <Button
        v-if="modelOverridden && !modelLocked"
        size="small"
        type="link"
        aria-label="恢复智能体默认模型"
        @click="emit('restoreModel')"
      >
        <template #icon><UndoOutlined /></template>
        恢复默认
      </Button>
      <Tag v-if="selectedModel && !selectedModel.supportsTools" color="orange">
        <template #icon><WarningOutlined /></template>
        当前模型不调用工具
      </Tag>

      <div class="ml-auto flex shrink-0 items-center gap-1">
        <!--
          额度常驻显性化：受限橙色警示，不限中性标签；额度不可用（空文案）时不出现。
          窄屏隐藏（额度在「详情」Popover 内仍完整可见），避免头部单行拥挤换行。
        -->
        <Tag
          v-if="quotaHint && !compact"
          class="m-0 hidden sm:inline-flex"
          :color="quotaLimited ? 'orange' : 'default'"
        >
          {{ quotaHint }}
        </Tag>
        <SamplingOverridePopover
          v-if="debugSampling && !compact"
          :disabled="streaming"
          :effective-parameters="effectiveParameters"
          @apply="(value) => emit('samplingApply', value)"
        />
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
        <Popover v-if="!compact" placement="bottomRight" trigger="click">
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
              <!-- 平台格式化的额度文案自带「今日额度」前缀，独立成行避免标签重复 -->
              <div v-if="quotaHint" class="text-muted-foreground">
                {{ quotaHint }}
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
  </div>
</template>
