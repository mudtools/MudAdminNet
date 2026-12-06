<script setup lang="ts">
import type { AiToolItem } from '@/api/ai/tool/model';

import { computed } from 'vue';

import { IconifyIcon } from '@mud/ui/icons';
import { Card, Tag } from 'antdv-next';

import { toolIcon, toolSourceColor } from './data';

defineOptions({ name: 'AiToolCard' });

const props = defineProps<{
  record: AiToolItem;
  scopeText: string;
}>();

const emit = defineEmits<{
  grant: [record: AiToolItem];
}>();

const icon = computed(() => toolIcon(props.record.toolKey));
const sourceColor = computed(() => toolSourceColor(props.record.toolKey));
/** 需授权工具用琥珀色、内置开放工具用绿色：角落光晕据此着色（纯装饰） */
const surface = computed(() =>
  props.record.requiresGrant ? 'bg-amber-500/10' : 'bg-emerald-500/10',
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
      <!-- 来源 + 授权形态：先在顶部回答「这是什么、谁能用」 -->
      <div class="flex flex-wrap items-center gap-1.5">
        <Tag :color="sourceColor">{{ record.source }}</Tag>
        <Tag :color="record.requiresGrant ? 'orange' : 'green'">
          {{
            record.requiresGrant
              ? $t('pages.ai.tool.grantRequired')
              : $t('pages.ai.tool.builtin')
          }}
        </Tag>
      </div>

      <!-- 身份区：图标 + 工具名称 + 工具标识 -->
      <div class="flex items-center gap-2.5">
        <span
          class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
        >
          <IconifyIcon class="size-5" :icon="icon" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="truncate text-sm font-medium" :title="record.displayName">
            {{ record.displayName }}
          </div>
          <div
            v-if="record.displayName !== record.name"
            class="text-muted-foreground mt-0.5 truncate font-mono text-xs"
            :title="record.name"
          >
            {{ record.name }}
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

      <div
        class="grid grid-cols-[64px_minmax(0,1fr)] items-center gap-x-3 gap-y-1.5 border-t pt-2.5 text-xs"
      >
        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.tool.visibleScope') }}
        </span>
        <span class="truncate" :title="scopeText">{{ scopeText }}</span>
      </div>

      <!-- 操作区固定在卡片底部 -->
      <div class="mt-auto flex items-center gap-0.5 border-t pt-1.5">
        <action-button
          v-access:code="['ai:tool:edit']"
          :disabled="!record.requiresGrant"
          @click="emit('grant', record)"
        >
          {{ $t('pages.ai.tool.configureGrant') }}
        </action-button>
      </div>
    </div>
  </Card>
</template>
