<!--
  发起中心流程卡片（纯展示）：图标块、标题、副标题、业务表单角标、禁用态。
  设计器「发起页展示」配置的 icon/color 优先，未知图标键回退 general。
-->
<script setup lang="ts">
import type { StartableDefinition, StartIconKey } from '../../../core/index.js';

import { computed } from 'vue';

import {
  AppstoreOutlined,
  CalendarOutlined,
  ClockCircleOutlined,
  CompassOutlined,
  FileTextOutlined,
  MoneyCollectOutlined,
  SafetyCertificateOutlined,
  ShoppingCartOutlined,
} from '@antdv-next/icons';
import { Tooltip } from 'antdv-next';

import {
  normalizeStartIconKey,
  resolveStartColor,
  segmentText,
} from '../../../core/index.js';

const props = defineProps<{
  active?: boolean;
  compact?: boolean;
  disabledReason?: string;
  item: StartableDefinition;
  keyword?: string;
}>();

const emit = defineEmits<{ select: [item: StartableDefinition] }>();

const ICONS: Record<StartIconKey, unknown> = {
  calendar: CalendarOutlined,
  leave: CalendarOutlined,
  travel: CompassOutlined,
  overtime: ClockCircleOutlined,
  expense: MoneyCollectOutlined,
  purchase: ShoppingCartOutlined,
  seal: SafetyCertificateOutlined,
  contract: FileTextOutlined,
  general: AppstoreOutlined,
};

const icon = computed(
  () => ICONS[normalizeStartIconKey(props.item.icon)] ?? AppstoreOutlined,
);
const color = computed(() => resolveStartColor(props.item));
const disabled = computed(() => Boolean(props.disabledReason));
const subtitle = computed(() => {
  const kind =
    props.item.formType === 1 ? '业务页面' : props.item.formName || '在线表单';
  return [kind, props.item.categoryName].filter(Boolean).join(' · ');
});
const titleSegments = computed(() =>
  segmentText(props.item.flowName ?? '未命名流程', props.keyword ?? ''),
);
const usage = computed(() => props.item.usageCount ?? 0);

function activate() {
  if (!disabled.value) {
    emit('select', props.item);
  }
}
</script>

<template>
  <Tooltip :title="disabledReason ?? item.description ?? ''">
    <button
      type="button"
      class="start-flow-card"
      :class="{ active, compact, disabled }"
      :disabled="disabled"
      @click="activate"
    >
      <span
        class="start-flow-card__icon"
        :style="{ background: `${color}1a`, color }"
      >
        <component :is="icon" />
      </span>
      <span class="start-flow-card__body">
        <span class="start-flow-card__title">
          <template v-for="(segment, index) in titleSegments" :key="index">
            <mark v-if="segment.hit">{{ segment.text }}</mark>
            <template v-else>{{ segment.text }}</template>
          </template>
          <span v-if="item.formType === 1" class="start-flow-card__badge"
            >业务</span
          >
        </span>
        <span class="start-flow-card__subtitle">{{ subtitle }}</span>
      </span>
      <span v-if="usage > 0 && !compact" class="start-flow-card__usage">
        近 90 天 {{ usage }} 次
      </span>
    </button>
  </Tooltip>
</template>

<style scoped>
.start-flow-card {
  display: flex;
  gap: 10px;
  align-items: center;
  width: 100%;
  padding: 12px;
  cursor: pointer;
  background: var(--ant-color-bg-container, #fff);
  border: 1px solid var(--ant-color-border, #e5e7eb);
  border-radius: 12px;
  transition:
    transform 0.15s ease,
    border-color 0.15s ease;
}

.start-flow-card:hover:not(.disabled),
.start-flow-card.active {
  border-color: var(--ant-color-primary, #1677ff);
  box-shadow: 0 2px 8px rgb(0 0 0 / 6%);
  transform: translateY(-2px);
}

.start-flow-card.compact {
  padding: 10px;
}

.start-flow-card.disabled {
  cursor: not-allowed;
  opacity: 0.6;
}

.start-flow-card__icon {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 40px;
  font-size: 18px;
  border-radius: 10px;
}

.start-flow-card__body {
  display: flex;
  flex: 1 1 auto;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
  text-align: left;
}

.start-flow-card__title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 14px;
  font-weight: 600;
  color: var(--ant-color-text, #111827);
  white-space: nowrap;
}

.start-flow-card__title mark {
  color: inherit;
  background: rgb(250 204 21 / 35%);
}

.start-flow-card__badge {
  padding: 0 4px;
  margin-left: 6px;
  font-size: 11px;
  font-weight: 400;
  color: var(--ant-color-text-secondary, #6b7280);
  border: 1px solid var(--ant-color-border, #e5e7eb);
  border-radius: 4px;
}

.start-flow-card__subtitle {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 12px;
  color: var(--ant-color-text-secondary, #6b7280);
  white-space: nowrap;
}

.start-flow-card__usage {
  flex: 0 0 auto;
  font-size: 11px;
  color: var(--ant-color-text-quaternary, #9ca3af);
}
</style>
