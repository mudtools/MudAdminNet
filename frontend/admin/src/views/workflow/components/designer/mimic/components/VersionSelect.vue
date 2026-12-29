<script setup lang="ts">
import type { ProcessDefinition } from '@/api/workflow/definition/model';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import { getHisListByKey } from '@/api/workflow/definition';
import { CheckOutlined, DownOutlined } from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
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

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const versions = ref<ProcessDefinition[]>([]);
const loading = ref(false);
const open = ref(false);
let loadSeq = 0;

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
  return item.isPublish === 1
    ? t('pages.workflow.mimic.status.published')
    : t('pages.workflow.mimic.status.unpublished');
}

async function loadVersions() {
  const current = ++loadSeq;
  if (!props.flowCode) {
    versions.value = [];
    loading.value = false;
    return;
  }
  loading.value = true;
  try {
    const list = (await getHisListByKey(props.flowCode)) ?? [];
    if (current === loadSeq) versions.value = list;
  } catch {
    if (current === loadSeq) versions.value = [];
  } finally {
    if (current === loadSeq) loading.value = false;
  }
}

watch(
  () => props.flowCode,
  () => {
    void loadVersions();
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  loadSeq++;
});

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
  <Tooltip
    :title="
      disabled ? $t('pages.workflow.mimic.versionSelect.noCode') : undefined
    "
  >
    <Popover
      :disabled="disabled"
      :open="open"
      placement="bottomRight"
      trigger="click"
      @open-change="(value: boolean) => (open = value)"
    >
      <Button size="small" :disabled="disabled">
        {{ $t('pages.workflow.mimic.versionSelect.button') }}
        <template #icon><DownOutlined class="text-xs" /></template>
      </Button>
      <template #content>
        <div class="flex w-[280px] flex-col gap-1">
          <span class="text-muted-foreground px-1 text-xs">
            {{ $t('pages.workflow.mimic.versionSelect.history') }}
          </span>
          <span class="text-muted-foreground px-1 pb-1 text-xs">
            {{ $t('pages.workflow.mimic.versionSelect.revisionHint') }}
          </span>
          <div v-if="loading" class="text-muted-foreground px-1 py-2 text-xs">
            {{ $t('pages.workflow.mimic.versionSelect.loading') }}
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
                {{ $t('pages.workflow.mimic.versionSelect.createFrom') }}
              </span>
              <span
                v-if="!isCurrent(item)"
                class="text-primary shrink-0 text-xs hover:underline"
                role="button"
                tabindex="0"
                @click.stop="handleCompare(item)"
                @keydown.enter.stop="handleCompare(item)"
              >
                {{ $t('pages.workflow.mimic.versionSelect.compare') }}
              </span>
            </button>
          </template>
          <span v-else class="text-muted-foreground px-1 py-2 text-xs">
            {{ $t('pages.workflow.mimic.versionSelect.empty') }}
          </span>
        </div>
      </template>
    </Popover>
  </Tooltip>
</template>
