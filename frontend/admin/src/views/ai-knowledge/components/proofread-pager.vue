<script setup lang="ts">
import { computed, ref } from 'vue';

import {
  CheckCircleFilled,
  CheckOutlined,
  LeftOutlined,
  RightOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, InputNumber } from 'antdv-next';

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    lowConfidencePages?: number[];
    modifiedPages?: number[];
    page: number;
    pageCount: number;
    reviewedPages?: number[];
  }>(),
  {
    disabled: false,
    lowConfidencePages: () => [],
    modifiedPages: () => [],
    reviewedPages: () => [],
  },
);

const emit = defineEmits<{
  change: [page: number];
  toggleReviewed: [reviewed: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const gotoValue = ref<null | number>(null);

const reviewedSet = computed(() => new Set(props.reviewedPages));
const modifiedSet = computed(() => new Set(props.modifiedPages));
const lowSet = computed(() => new Set(props.lowConfidencePages));

/** 页码着色优先级：已审阅（绿）> 已修改（橙）> 低置信（红） */
function pageColor(target: number) {
  if (reviewedSet.value.has(target)) {
    return 'green';
  }
  if (modifiedSet.value.has(target)) {
    return 'orange';
  }
  if (lowSet.value.has(target)) {
    return 'red';
  }
  return '';
}

const showPageList = computed(() => props.pageCount <= 12);

function submitGoto() {
  const value = gotoValue.value;
  if (value == null) {
    return;
  }
  const target = Math.min(Math.max(1, Math.trunc(value)), props.pageCount);
  gotoValue.value = null;
  if (target !== props.page) {
    emit('change', target);
  }
}
</script>

<template>
  <div class="flex flex-wrap items-center gap-2">
    <div class="flex flex-wrap items-center gap-2">
      <Button
        size="small"
        :disabled="disabled || page <= 1"
        @click="emit('change', page - 1)"
      >
        <template #icon><LeftOutlined /></template>
        {{ t('pages.ai.knowledge.proofread.prevPage') }}
      </Button>
      <Button
        size="small"
        :disabled="disabled || page >= pageCount"
        @click="emit('change', page + 1)"
      >
        <template #icon><RightOutlined /></template>
        {{ t('pages.ai.knowledge.proofread.nextPage') }}
      </Button>

      <template v-if="showPageList">
        <button
          v-for="target in pageCount"
          :key="target"
          type="button"
          class="proofread-page-dot"
          :class="[
            `is-${pageColor(target)}`,
            target === page ? 'is-current' : '',
          ]"
          :disabled="disabled"
          @click="emit('change', target)"
        >
          {{ target }}
        </button>
      </template>

      <span class="flex items-center gap-1 text-xs text-slate-500">
        {{ t('pages.ai.knowledge.proofread.gotoPage') }}
        <InputNumber
          v-model:value="gotoValue"
          size="small"
          class="w-20"
          :min="1"
          :max="pageCount"
          :disabled="disabled"
          @press-enter="submitGoto"
        />
        <span>/ {{ pageCount }}</span>
      </span>
    </div>

    <Button
      class="ml-auto"
      size="small"
      :type="reviewedSet.has(page) ? 'primary' : 'default'"
      :disabled="disabled"
      @click="emit('toggleReviewed', !reviewedSet.has(page))"
    >
      <template #icon>
        <CheckCircleFilled v-if="reviewedSet.has(page)" />
        <CheckOutlined v-else />
      </template>
      {{
        reviewedSet.has(page)
          ? t('pages.ai.knowledge.proofread.reviewed')
          : t('pages.ai.knowledge.proofread.markReviewed')
      }}
    </Button>
  </div>
</template>

<style scoped>
.proofread-page-dot {
  min-width: 26px;
  height: 26px;
  padding: 0 4px;
  font-size: 12px;
  color: #475569;
  cursor: pointer;
  background: #f1f5f9;
  border: 1px solid #e2e8f0;
  border-radius: 4px;
}

.proofread-page-dot.is-current {
  color: #fff;
  background: #2563eb;
  border-color: #2563eb;
}

.proofread-page-dot.is-red {
  border-color: #ef4444;
}

.proofread-page-dot.is-orange {
  border-color: #f59e0b;
}

.proofread-page-dot.is-green {
  border-color: #16a34a;
}

.proofread-page-dot:disabled {
  cursor: not-allowed;
  opacity: 0.6;
}
</style>
