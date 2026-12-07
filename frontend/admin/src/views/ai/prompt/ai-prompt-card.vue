<script setup lang="ts">
import type { AiPrompt } from '@/api/ai/prompt/model';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { IconifyIcon } from '@mud/ui/icons';
import { Card, Popconfirm, Tag, Tooltip } from 'antdv-next';

import { promptIcon } from './data';

defineOptions({ name: 'AiPromptCard' });

const props = defineProps<{
  record: AiPrompt;
}>();

const emit = defineEmits<{
  detail: [record: AiPrompt];
  edit: [record: AiPrompt];
  remove: [record: AiPrompt];
}>();

const icon = computed(() => promptIcon(props.record.promptKey));
const versionText = computed(() => `v${props.record.version ?? 1}`);
const updateText = computed(
  () => formatDateTime(props.record.updateTime ?? undefined) || '-',
);
const draftRefs = computed(() => props.record.referenceDraft ?? 0);
const publishedRefs = computed(() => props.record.referencePublished ?? 0);
const hasReference = computed(() => draftRefs.value + publishedRefs.value > 0);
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
      class="pointer-events-none absolute -top-14 -right-14 size-36 rounded-full bg-sky-500/10 transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
    ></span>
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-6 -right-6 size-20 rounded-full bg-sky-500/10 transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
    ></span>

    <div class="relative z-10 flex h-full flex-col gap-2.5">
      <!-- 身份区：图标 + 名称 + 提示词标识；名称点击进只读详情 -->
      <div class="flex items-center gap-2.5">
        <span
          class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
        >
          <IconifyIcon class="size-5" :icon="icon" />
        </span>
        <div class="min-w-0 flex-1">
          <div class="flex items-center gap-1.5">
            <button
              class="min-w-0 truncate text-left text-sm font-medium hover:underline"
              :title="record.name"
              type="button"
              @click="emit('detail', record)"
            >
              {{ record.name }}
            </button>
            <Tooltip
              v-if="record.isSlot"
              :title="$t('pages.ai.prompt.slotNotice')"
            >
              <Tag color="processing" class="shrink-0">
                {{ $t('pages.ai.prompt.slotTag') }}
              </Tag>
            </Tooltip>
          </div>
          <div
            class="text-muted-foreground mt-0.5 truncate font-mono text-xs"
            :title="record.promptKey"
          >
            {{ record.promptKey }}
          </div>
        </div>
      </div>

      <!-- 正文预览：提示词的核心信息，卡片直接给出前几行 -->
      <p
        class="bg-muted line-clamp-4 rounded-md px-2 py-1.5 text-xs leading-5 break-words whitespace-pre-wrap"
        :aria-label="$t('pages.ai.prompt.cardContentLabel')"
        :title="record.content"
      >
        {{ record.content }}
      </p>

      <!-- 信息表：标签列定宽、值列截断，行高一致 -->
      <div
        class="grid grid-cols-[64px_minmax(0,1fr)] items-center gap-x-3 gap-y-1.5 border-t pt-2.5 text-xs"
      >
        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.prompt.version') }}
        </span>
        <span>
          <Tag color="blue">{{ versionText }}</Tag>
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.prompt.referenceColumn') }}
        </span>
        <span>
          <Tooltip
            v-if="hasReference"
            :title="
              $t('pages.ai.prompt.referenceTooltip', {
                draft: draftRefs,
                published: publishedRefs,
              })
            "
          >
            <Tag :color="draftRefs > 0 ? 'orange' : 'default'">
              {{
                $t('pages.ai.prompt.referenceSummary', {
                  count: draftRefs + publishedRefs,
                })
              }}
            </Tag>
          </Tooltip>
          <span v-else class="text-muted-foreground">
            {{ $t('pages.ai.prompt.referenceNone') }}
          </span>
        </span>

        <span class="text-muted-foreground shrink-0">
          {{ $t('pages.ai.prompt.cardUpdateLabel') }}
        </span>
        <span class="truncate" :title="updateText">{{ updateText }}</span>

        <template v-if="record.remark">
          <span class="text-muted-foreground shrink-0">
            {{ $t('pages.ai.prompt.remark') }}
          </span>
          <span class="truncate" :title="record.remark">{{
            record.remark
          }}</span>
        </template>
      </div>

      <!-- 操作区固定在卡片底部 -->
      <div class="mt-auto flex items-center gap-0.5 border-t pt-1.5">
        <action-button @click="emit('detail', record)">
          {{ $t('pages.ai.prompt.detailOpen') }}
        </action-button>
        <action-button
          v-access:code="['ai:prompt:edit']"
          @click="emit('edit', record)"
        >
          {{ $t('pages.common.edit') }}
        </action-button>
        <Popconfirm
          placement="left"
          :title="$t('pages.ai.prompt.deleteConfirm')"
          @confirm="emit('remove', record)"
        >
          <action-button
            v-access:code="['ai:prompt:remove']"
            danger
            @click.stop=""
          >
            {{ $t('pages.common.delete') }}
          </action-button>
        </Popconfirm>
      </div>
    </div>
  </Card>
</template>
