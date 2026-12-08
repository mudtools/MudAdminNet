<script setup lang="ts">
import type { AiAgentOption } from '@mud/contracts/ai';

import { computed } from 'vue';

import { IconifyIcon } from '@mud/ui/icons';
import { Button, Empty, Tag } from 'antdv-next';

/**
 * 首屏智能体卡片墙（docs/需求说明-05-AI.md）：
 * 业务用户"不知道该问什么"，下拉不利于能力发现；卡片同时承载开场白与推荐问题。
 * 数据全部来自已发布的 `AiAgentBasicConfig`（backgroundImg / openScript / openQuestions），零后端成本。
 */
const props = defineProps<{
  agents: AiAgentOption[];
  selectedAgentId?: null | number | string;
}>();

const emit = defineEmits<{
  pick: [payload: { agentId: number | string; question?: null | string }];
}>();

/** 未配置图标时的统一兜底（与 chat-header、管理端卡片同口径） */
const DEFAULT_AGENT_ICON = 'lucide:bot';

const items = computed(() => props.agents);

/** 预选的默认智能体：提供「直接开始」捷径，避免想直接提问的用户被卡片墙卡住 */
const preselect = computed(
  () =>
    items.value.find(
      (agent) => String(agent.agentId) === String(props.selectedAgentId),
    ) ?? null,
);

/** 开场问题：最多取 4 条，避免卡片过高 */
function questions(agent: AiAgentOption) {
  return (agent.basic?.openQuestions ?? []).filter(Boolean).slice(0, 4);
}

function pick(agent: AiAgentOption, question?: string) {
  emit('pick', { agentId: agent.agentId, question });
}
</script>

<template>
  <div class="flex h-full min-h-0 flex-col gap-3 overflow-auto p-0.5">
    <!-- 面板头：与「AI 用量」页同一视觉语言（图标方块 + 渐隐光斑 + 淡色水印） -->
    <div class="enter-y card-box relative shrink-0 overflow-hidden p-4">
      <div
        class="bg-primary/10 pointer-events-none absolute -top-16 -right-10 size-44 animate-pulse rounded-full blur-2xl"
      ></div>
      <div
        class="bg-primary/5 pointer-events-none absolute -bottom-24 left-1/3 size-40 rounded-full blur-2xl"
      ></div>
      <span
        class="icon-[lucide--sparkles] text-primary/5 pointer-events-none absolute -right-2 -bottom-8 size-32"
      ></span>
      <div class="relative flex flex-wrap items-center justify-between gap-3">
        <div class="flex items-center gap-3">
          <div
            class="bg-primary flex-center size-10 shrink-0 rounded-lg text-white shadow-sm"
          >
            <span class="icon-[lucide--bot] size-5"></span>
          </div>
          <div>
            <div class="text-[16px] font-medium">选择一个智能体开始对话</div>
            <div class="text-muted-foreground mt-1 text-xs">
              每个智能体绑定不同的知识库与能力；选择后可查看开场白与推荐问题。
            </div>
          </div>
        </div>
        <Button v-if="preselect" size="small" @click="pick(preselect)">
          <template #icon>
            <span class="icon-[lucide--zap] size-3.5"></span>
          </template>
          使用默认智能体直接开始
        </Button>
      </div>
    </div>

    <Empty
      v-if="items.length === 0"
      description="暂无可用智能体，请先在「AI 智能体」中发布"
    />

    <div v-else class="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3">
      <div v-for="agent in items" :key="String(agent.agentId)" class="enter-y">
        <div
          class="group card-box hover:shadow-float hover:border-primary/40 relative flex h-full flex-col gap-2 overflow-hidden p-4 transition-all duration-300 hover:-translate-y-1"
        >
          <div
            class="bg-primary pointer-events-none absolute -top-10 -right-10 size-24 rounded-full opacity-[0.06] transition-transform duration-500 group-hover:scale-150"
          ></div>

          <div class="relative flex items-start justify-between gap-2">
            <div class="flex min-w-0 items-center gap-2.5">
              <span
                class="bg-primary/10 text-primary flex-center size-9 shrink-0 rounded-lg transition-transform duration-300 group-hover:scale-110 group-hover:-rotate-6"
              >
                <IconifyIcon
                  class="size-4"
                  :icon="agent.icon || DEFAULT_AGENT_ICON"
                />
              </span>
              <span class="truncate text-base font-medium">
                {{ agent.name }}
              </span>
            </div>
            <Tag v-if="agent.isBuiltIn" color="blue">内置</Tag>
          </div>

          <p class="text-muted-foreground line-clamp-2 min-h-[2.5rem] text-sm">
            {{ agent.description || agent.basic?.openScript || '暂无说明' }}
          </p>

          <div v-if="questions(agent).length" class="flex flex-wrap gap-1.5">
            <Button
              v-for="question in questions(agent)"
              :key="question"
              size="small"
              type="text"
              class="!h-auto !px-2 !py-1 text-left text-xs"
              @click="pick(agent, question)"
            >
              {{ question }}
            </Button>
          </div>

          <div class="relative mt-auto flex justify-end">
            <Button
              :type="
                String(agent.agentId) === String(props.selectedAgentId)
                  ? 'primary'
                  : 'default'
              "
              size="small"
              @click="pick(agent)"
            >
              开始对话
            </Button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
