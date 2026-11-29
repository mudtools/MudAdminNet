<script setup lang="ts">
import type { ProcessDefinition } from '@/api/workflow/definition/model';

import { computed, ref, watch } from 'vue';

import { getHisListByKey } from '@/api/workflow/definition';
import { CheckOutlined, DownOutlined } from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { Button, Popover, Tag, Tooltip } from 'antdv-next';

defineOptions({ name: 'VersionSelect' });

const props = withDefaults(
  defineProps<{
    canCopy?: boolean;
    currentId?: null | string;
    flowCode?: string;
  }>(),
  { currentId: null, flowCode: '', canCopy: false },
);

const emit = defineEmits<{
  compare: [id: string];
  copy: [id: string];
  select: [id: string];
}>();

const versions = ref<ProcessDefinition[]>([]);
const loading = ref(false);
const open = ref(false);

const disabled = computed(() => !props.flowCode);

function isCurrent(item: ProcessDefinition): boolean {
  return (
    Boolean(props.currentId) && String(item.id) === String(props.currentId)
  );
}

function versionLabel(item: ProcessDefinition): string {
  return item.version ? `V${item.version}` : `#${item.id}`;
}

function statusLabel(item: ProcessDefinition): string {
  return item.isPublish === 1 ? '已发布' : '未发布';
}

async function loadVersions() {
  if (!props.flowCode) {
    versions.value = [];
    return;
  }
  loading.value = true;
  try {
    versions.value = (await getHisListByKey(props.flowCode)) ?? [];
  } catch {
    versions.value = [];
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.flowCode,
  () => {
    void loadVersions();
  },
  { immediate: true },
);

function handleSelect(item: ProcessDefinition) {
  open.value = false;
  if (isCurrent(item)) return;
  emit('select', String(item.id));
}

function handleCopy(item: ProcessDefinition) {
  open.value = false;
  emit('copy', String(item.id));
}

function handleCompare(item: ProcessDefinition) {
  open.value = false;
  emit('compare', String(item.id));
}
</script>

<template>
  <Tooltip :title="disabled ? '请先填写流程编码' : undefined">
    <Popover
      :disabled="disabled"
      :open="open"
      placement="bottomRight"
      trigger="click"
      @open-change="(value: boolean) => (open = value)"
    >
      <Button size="small" :disabled="disabled">
        版本
        <template #icon><DownOutlined class="text-xs" /></template>
      </Button>
      <template #content>
        <div class="flex w-[280px] flex-col gap-1">
          <span class="text-muted-foreground px-1 text-xs">
            历史版本（只读查看）
          </span>
          <div v-if="loading" class="text-muted-foreground px-1 py-2 text-xs">
            加载中…
          </div>
          <template v-else-if="versions.length > 0">
            <button
              v-for="item in versions"
              :key="item.id"
              type="button"
              class="hover:bg-muted/60 flex items-center gap-2 rounded px-2 py-1.5 text-left"
              @click="handleSelect(item)"
            >
              <span class="text-xs font-medium">{{ versionLabel(item) }}</span>
              <Tag
                :color="item.isPublish === 1 ? 'green' : 'default'"
                class="!m-0"
              >
                {{ statusLabel(item) }}
              </Tag>
              <span
                class="text-muted-foreground min-w-0 flex-1 truncate text-xs"
              >
                {{ formatDateTime(item.createTime) }}
              </span>
              <CheckOutlined
                v-if="isCurrent(item)"
                class="text-primary text-xs"
              />
              <span
                v-else-if="canCopy"
                class="text-primary shrink-0 text-xs hover:underline"
                role="button"
                tabindex="0"
                @click.stop="handleCopy(item)"
                @keydown.enter.stop="handleCopy(item)"
              >
                以此版本新建
              </span>
              <span
                v-if="!isCurrent(item)"
                class="text-primary shrink-0 text-xs hover:underline"
                role="button"
                tabindex="0"
                @click.stop="handleCompare(item)"
                @keydown.enter.stop="handleCompare(item)"
              >
                对比
              </span>
            </button>
          </template>
          <span v-else class="text-muted-foreground px-1 py-2 text-xs">
            暂无历史版本
          </span>
        </div>
      </template>
    </Popover>
  </Tooltip>
</template>
