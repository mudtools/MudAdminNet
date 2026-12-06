<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { Card, Tag } from 'antdv-next';

import { domainLabels } from './data';

defineOptions({ name: 'AiAgentCard' });

const props = defineProps<{
  record: AiAgent;
}>();

const emit = defineEmits<{
  edit: [record: AiAgent];
  publish: [record: AiAgent];
  toggleStatus: [record: AiAgent];
  versions: [record: AiAgent];
}>();

const statusEnabled = computed(() => props.record.status === '0');
const domains = computed(() => domainLabels(props.record.visibleDomains));
const publishedText = computed(() =>
  props.record.publishedVersionNo ? `v${props.record.publishedVersionNo}` : '',
);
const updateText = computed(
  () => formatDateTime(props.record.updateTime ?? undefined) || '-',
);
/** 启用态绿色、停用态中性灰：卡片角落光晕据此着色（纯装饰） */
const surface = computed(() =>
  statusEnabled.value ? 'bg-emerald-500/10' : 'bg-zinc-500/10',
);
</script>

<template>
  <Card
    class="group relative overflow-hidden transition-colors"
    size="small"
    :styles="{
      body: { display: 'flex', flexDirection: 'column', height: '100%' },
    }"
  >
    <!-- 两层同心圆光晕，悬停放大（纯装饰，不参与交互与读屏） -->
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-14 -right-14 size-36 rounded-full transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
      :class="surface"
    ></span>
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-6 -right-6 size-20 rounded-full transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
      :class="surface"
    ></span>

    <div class="relative z-10 flex h-full flex-col gap-2.5">
      <!-- 状态行：启停状态 + 内置标记，右侧发布版本 -->
      <div class="flex flex-wrap items-center gap-1.5">
        <Tag :color="statusEnabled ? 'green' : 'default'">
          {{
            statusEnabled
              ? $t('pages.ai.agent.enabled')
              : $t('pages.ai.agent.disabled')
          }}
        </Tag>
        <Tag v-if="record.isBuiltIn" color="blue">
          {{ $t('pages.ai.agent.builtInTag') }}
        </Tag>
        <span
          v-if="publishedText"
          class="ml-auto inline-flex shrink-0 items-center gap-1 text-xs"
        >
          <span class="text-muted-foreground">
            {{ $t('pages.ai.agent.cardPublishedLabel') }}
          </span>
          <span class="font-mono font-medium">{{ publishedText }}</span>
        </span>
        <span v-else class="text-muted-foreground ml-auto shrink-0 text-xs">
          {{ $t('pages.ai.agent.unpublished') }}
        </span>
      </div>

      <!-- 身份区：图标 + 名称 + 智能体标识 -->
      <div class="flex items-center gap-2.5">
        <span
          class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
        >
          <IconifyIcon class="size-5" icon="lucide:bot" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="truncate text-sm font-medium" :title="record.name">
            {{ record.name }}
          </div>
          <div
            class="text-muted-foreground mt-0.5 truncate font-mono text-xs"
            :title="record.agentKey"
          >
            {{ record.agentKey }}
          </div>
        </div>
      </div>

      <p
        v-if="record.description"
        class="text-muted-foreground line-clamp-2 text-xs leading-5"
        :title="record.description"
      >
        {{ record.description }}
      </p>

      <!-- 信息表：标签列定宽、值列截断，行高一致 -->
      <div
        class="grid grid-cols-[64px_minmax(0,1fr)] items-center gap-x-3 gap-y-1.5 border-t pt-2.5 text-xs"
      >
        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.agent.cardDomainLabel') }}
        </span>
        <span class="flex flex-wrap items-center gap-1">
          <Tag v-for="domain in domains" :key="domain" color="blue">
            {{ domain }}
          </Tag>
          <span v-if="domains.length === 0" class="text-muted-foreground">
            -
          </span>
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.agent.cardUpdateLabel') }}
        </span>
        <span class="truncate" :title="updateText">{{ updateText }}</span>
      </div>

      <!-- 操作区固定在卡片底部 -->
      <div class="mt-auto flex items-center gap-0.5 border-t pt-1.5">
        <action-button
          v-access:code="['ai:agent:edit']"
          @click="emit('edit', record)"
        >
          {{ $t('pages.ai.agent.editConfig') }}
        </action-button>
        <action-button
          v-access:code="['ai:agent:query']"
          @click="emit('versions', record)"
        >
          {{ $t('pages.ai.agent.versionHistory') }}
        </action-button>
        <action-button
          v-access:code="['ai:agent:publish']"
          :disabled="!record.draftVersionId"
          @click="emit('publish', record)"
        >
          {{ $t('pages.ai.agent.publish') }}
        </action-button>
        <span class="ml-auto shrink-0">
          <action-button
            v-access:code="['ai:agent:edit']"
            @click="emit('toggleStatus', record)"
          >
            {{
              statusEnabled
                ? $t('pages.ai.agent.disableAction')
                : $t('pages.ai.agent.enableAction')
            }}
          </action-button>
        </span>
      </div>
    </div>
  </Card>
</template>
