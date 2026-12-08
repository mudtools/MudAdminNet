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
  <div class="flex h-full min-h-0 flex-col gap-4 overflow-auto p-1">
    <div class="flex flex-wrap items-start justify-between gap-3">
      <div class="flex flex-col gap-1">
        <h2 class="text-lg font-medium">选择一个智能体开始对话</h2>
        <p class="text-muted-foreground text-sm">
          每个智能体绑定不同的知识库与能力；选择后可查看开场白与推荐问题。
        </p>
      </div>
      <Button v-if="preselect" size="small" @click="pick(preselect)">
        使用默认智能体直接开始
      </Button>
    </div>

    <Empty
      v-if="items.length === 0"
      description="暂无可用智能体，请先在「AI 智能体」中发布"
    />

    <div v-else class="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3">
      <div
        v-for="agent in items"
        :key="String(agent.agentId)"
        class="bg-card border-border hover:border-primary flex flex-col gap-2 rounded-lg border p-4 transition-colors"
      >
        <div class="flex items-start justify-between gap-2">
          <div class="flex min-w-0 items-center gap-2">
            <IconifyIcon
              class="text-primary size-4 shrink-0"
              :icon="agent.icon || DEFAULT_AGENT_ICON"
            />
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

        <div class="mt-auto flex justify-end">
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
</template>
