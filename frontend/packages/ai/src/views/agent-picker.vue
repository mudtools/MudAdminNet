<script setup lang="ts">
import type { ID } from '@mud/contracts';
import type { AiAgentOption } from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import { SearchOutlined } from '@antdv-next/icons';
import { IconifyIcon } from '@mud/ui/icons';
import { Button, Empty, Input, Tag } from 'antdv-next';

/**
 * 首屏智能体卡片墙（docs/需求说明-05-AI.md）：
 * 业务用户"不知道该问什么"，下拉不利于能力发现；卡片同时承载说明、推荐问题与绑定模型。
 * 数据全部来自已发布的 `AiAgentBasicConfig`（backgroundImg / openScript / openQuestions），零后端成本。
 *
 * 信息层级（由产品侧收敛，避免卡片越堆越杂）：
 * 1. 名称 + 标识 + 内置/当前对话标记 —— 先回答「这是谁」；
 * 2. 能力说明（描述优先，缺省回落到开场白）—— 再回答「能干什么」，缺省时不渲染"暂无说明"这类死文案；
 * 3. 推荐问题（最多 3 条）—— 给"不知道问什么"的用户一个可以直接点的起点；
 * 4. 绑定模型 + 主行动 —— 兜底信息与出口固定贴底，卡片等高、行动位置一致。
 */
const props = defineProps<{
  agents: AiAgentOption[];
  /** 是否展示「有未发布改动」：只有能编辑智能体的人（管理端）才关心草稿状态 */
  canManageAgents?: boolean;
  selectedAgentId?: ID | null;
}>();

const emit = defineEmits<{
  pick: [payload: { agentId: ID; question?: null | string }];
}>();

/** 未配置图标时的统一兜底（与 chat-header、管理端卡片同口径） */
const DEFAULT_AGENT_ICON = 'lucide:bot';

/** 卡片内最多展示 3 条推荐问题：再多会撑高卡片，其余问题进入对话后仍可见 */
const MAX_QUESTIONS = 3;

/** 智能体较少时搜索框只是占位噪音，超过该数量才出现 */
const SEARCH_THRESHOLD = 4;

const items = computed(() => props.agents);

/** 名称/标识/说明/开场白本地过滤：智能体多时避免逐张卡片扫读 */
const keyword = ref('');

const filtered = computed(() => {
  const keywordText = keyword.value.trim().toLowerCase();
  if (!keywordText) {
    return items.value;
  }
  return items.value.filter((agent) =>
    [agent.name, agent.agentKey, agent.description, agent.basic?.openScript]
      .filter((text): text is string => Boolean(text))
      .some((text) => text.toLowerCase().includes(keywordText)),
  );
});

/** 首次进入时默认选中的智能体：提供「直接开始」捷径，避免想直接提问的用户被卡片墙卡住 */
const preselect = computed(
  () =>
    items.value.find(
      (agent) => String(agent.agentId) === String(props.selectedAgentId),
    ) ?? null,
);

function isCurrent(agent: AiAgentOption) {
  return String(agent.agentId) === String(props.selectedAgentId);
}

/**
 * 「有未发布改动」：卡片展示的是已发布快照（助手端真实能力），
 * 草稿改动发布前不会生效，只给能去发布的编辑者一个提醒。
 */
function showsDraftHint(agent: AiAgentOption) {
  return props.canManageAgents === true && agent.hasUnpublishedDraft === true;
}

/** 能力说明：描述优先，缺省用开场白兜底；两者都空时返回空串，由模板决定不渲染 */
function summaryOf(agent: AiAgentOption) {
  return (
    (agent.description ?? '').trim() || (agent.basic?.openScript ?? '').trim()
  );
}

/** 开场问题：最多取 3 条，避免卡片过高 */
function questions(agent: AiAgentOption) {
  return (agent.basic?.openQuestions ?? [])
    .filter(Boolean)
    .slice(0, MAX_QUESTIONS);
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
          <div class="min-w-0">
            <div class="text-[16px] font-medium">选择一个智能体开始对话</div>
            <div class="text-muted-foreground mt-1 text-xs">
              不同智能体绑定了不同的知识库、工具与模型；点卡片即可开始，也可以直接点推荐问题提问。
            </div>
          </div>
        </div>
        <!-- 默认智能体捷径：带上名字，避免"默认"是哪个说不清 -->
        <Button v-if="preselect" size="small" @click="pick(preselect)">
          <template #icon>
            <span class="icon-[lucide--zap] size-3.5"></span>
          </template>
          用「{{ preselect.name }}」直接开始
        </Button>
      </div>
      <!-- 智能体多时才出现的本地搜索：只按名称/标识/说明/开场白过滤，不发请求 -->
      <div
        v-if="items.length > SEARCH_THRESHOLD"
        class="relative mt-3 flex max-w-md items-center gap-2"
      >
        <Input
          v-model:value="keyword"
          allow-clear
          size="small"
          placeholder="搜索智能体名称或说明"
        >
          <template #prefix>
            <SearchOutlined class="text-muted-foreground" />
          </template>
        </Input>
        <span class="text-muted-foreground shrink-0 text-xs">
          {{ filtered.length }} / {{ items.length }}
        </span>
      </div>
    </div>

    <Empty
      v-if="items.length === 0"
      description="暂无可用智能体，请先在「AI 智能体」中发布"
    />

    <div
      v-else-if="filtered.length === 0"
      class="flex flex-col items-center gap-2 py-10"
    >
      <span class="text-muted-foreground text-sm">
        没有匹配「{{ keyword.trim() }}」的智能体
      </span>
      <Button size="small" @click="keyword = ''">清空搜索</Button>
    </div>

    <div v-else class="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3">
      <div
        v-for="agent in filtered"
        :key="String(agent.agentId)"
        class="enter-y"
      >
        <!-- 整卡可点（键盘用户仍可聚焦底部的真实按钮），内层按钮 stop 防止重复触发 -->
        <div
          class="group card-box hover:shadow-float hover:border-primary/40 relative flex h-full cursor-pointer flex-col gap-3 overflow-hidden p-4 transition-all duration-300 hover:-translate-y-1"
          :class="
            isCurrent(agent) ? 'border-primary/60 ring-primary/30 ring-1' : ''
          "
          @click="pick(agent)"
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
              <div class="min-w-0">
                <div class="flex min-w-0 items-center gap-1.5">
                  <span class="truncate text-base font-medium">
                    {{ agent.name }}
                  </span>
                  <Tag v-if="agent.isBuiltIn" class="m-0 shrink-0" color="blue">
                    内置
                  </Tag>
                </div>
                <div
                  class="text-muted-foreground truncate font-mono text-[11px]"
                >
                  {{ agent.agentKey }}
                </div>
              </div>
            </div>
            <div class="flex shrink-0 flex-col items-end gap-1">
              <Tag v-if="isCurrent(agent)" class="m-0" color="processing">
                当前对话
              </Tag>
              <Tag v-if="showsDraftHint(agent)" class="m-0" color="orange">
                有未发布改动
              </Tag>
            </div>
          </div>

          <!-- 能力说明：描述优先、开场白兜底；两者都缺时给一句弱提示，避免卡片中段出现大片空白 -->
          <p
            v-if="summaryOf(agent)"
            class="text-muted-foreground line-clamp-2 text-sm"
          >
            {{ summaryOf(agent) }}
          </p>
          <p
            v-else
            class="text-muted-foreground/70 flex items-center gap-1 text-xs"
          >
            <span class="icon-[lucide--pen-line] size-3 shrink-0"></span>
            该智能体尚未填写能力说明
          </p>

          <!-- 能力规模：知识库 / 工具 / MCP 数量。0 值也展示，「这是通用助手，不查知识库」这类差异才看得出 -->
          <div
            class="text-muted-foreground flex flex-wrap items-center gap-x-3 gap-y-1 text-[11px]"
          >
            <span class="inline-flex items-center gap-1">
              <span class="icon-[lucide--library] size-3 shrink-0"></span>
              {{ agent.knowledgeCount ?? 0 }} 个知识库
            </span>
            <span class="inline-flex items-center gap-1">
              <span class="icon-[lucide--wrench] size-3 shrink-0"></span>
              {{ agent.toolCount ?? 0 }} 个工具
            </span>
            <span
              v-if="(agent.mcpServerCount ?? 0) > 0"
              class="inline-flex items-center gap-1"
            >
              <span class="icon-[lucide--plug] size-3 shrink-0"></span>
              {{ agent.mcpServerCount }} 个 MCP
            </span>
          </div>

          <!-- 推荐问题：点一下即带问题进入对话，替"不知道该问什么"的用户给出起点 -->
          <div
            v-if="questions(agent).length"
            class="flex flex-col items-start gap-1.5"
          >
            <button
              v-for="question in questions(agent)"
              :key="question"
              type="button"
              class="border-border/70 hover:border-primary/40 hover:text-primary inline-flex max-w-full items-center gap-1.5 rounded-full border px-2.5 py-1 text-left text-xs transition-colors"
              @click.stop="pick(agent, question)"
            >
              <span
                class="icon-[lucide--message-circle-question] size-3 shrink-0 opacity-60"
              ></span>
              <span class="truncate">{{ question }}</span>
            </button>
          </div>

          <!-- 底部：绑定模型（兜底信息）+ 主行动；当前智能体改成「继续对话」 -->
          <div class="relative mt-auto flex items-center justify-between gap-2">
            <span
              class="text-muted-foreground flex min-w-0 items-center gap-1 text-[11px]"
            >
              <span class="icon-[lucide--cpu] size-3 shrink-0"></span>
              <span class="truncate font-mono" :title="agent.modelKey">
                {{ agent.modelKey }}
              </span>
            </span>
            <Button
              :type="isCurrent(agent) ? 'primary' : 'default'"
              class="shrink-0"
              size="small"
              @click.stop="pick(agent)"
            >
              <template #icon>
                <span
                  class="size-3.5"
                  :class="
                    isCurrent(agent)
                      ? 'icon-[lucide--message-circle]'
                      : 'icon-[lucide--message-circle-plus]'
                  "
                ></span>
              </template>
              {{ isCurrent(agent) ? '继续对话' : '开始对话' }}
            </Button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
