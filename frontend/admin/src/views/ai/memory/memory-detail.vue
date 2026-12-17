<script setup lang="ts">
import type { AiMemoryItem } from '@mud/contracts/ai';

import { computed } from 'vue';

import { dictLabel, getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Modal, Tag } from 'antdv-next';

import { formatDateTimeValue, formatExpireTime } from './helpers';

const props = defineProps<{
  open: boolean;
  record: AiMemoryItem | null;
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const visible = computed({
  get: () => props.open,
  set: (value) => emit('update:open', value),
});

const expireText = computed(() =>
  props.record
    ? formatExpireTime(props.record.expireTime, t('pages.ai.memory.longTerm'))
    : '',
);

const updateText = computed(() =>
  props.record ? formatDateTimeValue(props.record.updateTime) : '',
);

/** 记忆类型文案取字典 */
const memoryTypeOptions = computed(() =>
  getDictOptions(DictEnum.AI_MEMORY_TYPE),
);
</script>

<template>
  <Modal
    v-model:open="visible"
    :footer="null"
    :title="$t('pages.ai.memory.detailTitle')"
    width="640px"
  >
    <div v-if="record" class="detail">
      <div class="detail-row">
        <span class="label">{{ $t('pages.ai.memory.typeLabel') }}</span>
        <Tag>{{ dictLabel(memoryTypeOptions, record.memoryType) }}</Tag>
      </div>
      <div class="detail-row">
        <span class="label">{{ $t('pages.ai.memory.contentLabel') }}</span>
        <div class="content">{{ record.content }}</div>
      </div>
      <div class="detail-row">
        <span class="label">{{ $t('pages.ai.memory.keywordsLabel') }}</span>
        <span>{{ record.keywords || '-' }}</span>
      </div>
      <div class="detail-row">
        <span class="label">{{ $t('pages.ai.memory.importanceLabel') }}</span>
        <span>{{ record.importance }}</span>
      </div>
      <div class="detail-row">
        <span class="label">{{ $t('pages.ai.memory.expireTimeLabel') }}</span>
        <span>{{ expireText }}</span>
      </div>
      <div class="detail-row">
        <span class="label">{{ $t('pages.ai.memory.columnUpdateTime') }}</span>
        <span>{{ updateText }}</span>
      </div>
    </div>
  </Modal>
</template>

<style scoped>
.detail {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.detail-row {
  display: flex;
  gap: 12px;
  align-items: flex-start;
}

.label {
  flex-shrink: 0;
  width: 72px;
  color: var(--ant-color-text-secondary);
}

.content {
  overflow-wrap: anywhere;
  white-space: pre-wrap;
}
</style>
