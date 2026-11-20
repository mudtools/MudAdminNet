<script setup lang="ts">
import type { Flow } from '@/api/workflow/instance/model';

import type { NodeRuntime } from '../composables/use-preview-model';
import type { ApprovalStep } from '../model/types';

import { computed, ref, watch } from 'vue';

import { ossInfo } from '@/api/system/oss';
import {
  CheckCircleFilled,
  ClockCircleOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { Tag } from 'antdv-next';

import { approvalStepSummary } from '../model/summary';

defineOptions({ name: 'PreviewApprovalCard' });

const props = withDefaults(
  defineProps<{
    expanded?: boolean;
    nameMap?: Record<string, string>;
    runtime?: NodeRuntime;
    selectable?: boolean;
    selected?: boolean;
    step: ApprovalStep;
  }>(),
  {
    expanded: true,
    nameMap: () => ({}),
    runtime: undefined,
    selectable: false,
    selected: false,
  },
);

const emit = defineEmits<{ select: [step: ApprovalStep] }>();

const summary = computed(() => approvalStepSummary(props.step, props.nameMap));

const status = computed(() => props.runtime?.status ?? -1);

const statusMeta = computed(() => {
  if (status.value === 2) return { color: 'green', label: '已完成' };
  if (status.value === 1) return { color: 'orange', label: '审批中' };
  if (status.value === 0) return { color: 'default', label: '未开始' };
  return null;
});

const history = computed(() => props.runtime?.history ?? []);
const promptItems = computed(() => props.runtime?.promptContent?.info ?? []);

/** 审批记录附件：ext 存 OSS id 列表（逗号分隔），与审批时间线保持一致 */
interface AttachmentInfo {
  name: string;
  url: string;
}

const attachments = ref<Record<string, AttachmentInfo[]>>({});

watch(
  history,
  async (rows) => {
    await Promise.all(
      rows.map(async (item: Flow) => {
        if (!item.ext || attachments.value[item.id]) return;
        try {
          const files = await ossInfo(item.ext.split(',').filter(Boolean));
          attachments.value = {
            ...attachments.value,
            [item.id]: files.map((file) => ({
              name: file.originalName,
              url: file.url,
            })),
          };
        } catch {
          // 附件读取失败不影响审批记录展示
        }
      }),
    );
  },
  { immediate: true },
);
</script>

<template>
  <div
    class="bg-card border-border rounded-lg border px-3 py-2 transition-shadow"
    :class="[
      selectable ? 'hover:border-primary cursor-pointer' : '',
      selected ? 'border-primary ring-primary/30 ring-2' : '',
      status === 1 && !selected ? 'ring-2 ring-amber-300' : '',
    ]"
    :role="selectable ? 'button' : undefined"
    :tabindex="selectable ? 0 : undefined"
    @click="selectable && emit('select', step)"
    @keydown.enter="selectable && emit('select', step)"
  >
    <div class="flex items-center gap-2">
      <span
        class="bg-primary/10 text-primary flex size-7 items-center justify-center rounded-full"
      >
        <UserOutlined class="text-xs" />
      </span>
      <div class="min-w-0 flex-1">
        <div class="flex items-center gap-2">
          <span class="truncate text-sm font-medium">{{ step.name }}</span>
          <Tag v-if="statusMeta" :color="statusMeta.color" class="!m-0">
            {{ statusMeta.label }}
          </Tag>
        </div>
        <div class="text-muted-foreground truncate text-xs">{{ summary }}</div>
      </div>
      <CheckCircleFilled v-if="status === 2" class="text-sm text-emerald-500" />
      <ClockCircleOutlined
        v-else-if="status === 1"
        class="text-sm text-amber-500"
      />
    </div>

    <div v-if="expanded && promptItems.length > 0" class="mt-2 border-t pt-2">
      <div
        v-for="(item, index) in promptItems"
        :key="index"
        class="text-muted-foreground text-xs"
      >
        {{ item.prefix }}{{ item.content }}
      </div>
    </div>

    <div
      v-if="expanded && history.length > 0"
      class="mt-2 flex flex-col gap-2 border-t pt-2"
    >
      <div
        v-for="item in history"
        :key="item.id"
        class="bg-muted/30 rounded-md px-2 py-1.5"
      >
        <div class="flex items-center justify-between gap-2">
          <span class="text-xs font-medium">
            {{ item.approverName || item.approveName || item.approver }}
          </span>
          <span class="text-muted-foreground text-xs">{{
            item.createTime
          }}</span>
        </div>
        <div v-if="item.message" class="text-muted-foreground mt-1 text-xs">
          {{ item.message }}
        </div>
        <div
          v-if="attachments[item.id]?.length"
          class="mt-1 flex flex-wrap gap-2"
        >
          <a
            v-for="file in attachments[item.id]"
            :key="file.url"
            class="text-primary text-xs hover:underline"
            :href="file.url"
            rel="noopener"
            target="_blank"
          >
            {{ file.name }}
          </a>
        </div>
      </div>
    </div>
  </div>
</template>
