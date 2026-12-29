<script setup lang="ts">
import type { Branch } from '@mud/workflow/core';

import { computed, ref } from 'vue';

import {
  DeleteOutlined,
  DownOutlined,
  ExclamationCircleFilled,
  RightOutlined,
  UpOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { conditionSummary, firstBranchError } from '@mud/workflow/core';
import { Button, Modal, Tooltip } from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';

defineOptions({ name: 'BranchRow' });

const props = withDefaults(
  defineProps<{
    branch: Branch;
    /** 所属块为规则集时按规则语义展示 */
    decision?: boolean;
    index: number;
    length: number;
    /** lane：横向泳道列；row：纵向优先级行 */
    mode?: 'lane' | 'row';
    nextDefault?: boolean;
  }>(),
  { decision: false, mode: 'row', nextDefault: false },
);

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const editor = useFlowEditor();
const expanded = ref(true);

const selected = computed(() => {
  const selection = editor.selection.value;
  return (
    selection.type === 'condition' && selection.branchId === props.branch.id
  );
});

const isParallel = computed(() => props.branch.condition === undefined);
const isDefault = computed(
  () => props.branch.condition !== undefined && !props.branch.condition.trim(),
);
const title = computed(() => {
  if (props.decision) {
    return isDefault.value
      ? t('pages.workflow.mimic.branchRow.elseRule')
      : t('pages.workflow.mimic.branchRow.rule', { index: props.index + 1 });
  }
  if (isParallel.value)
    return t('pages.workflow.mimic.branchRow.branch', {
      index: props.index + 1,
    });
  if (isDefault.value)
    return t('pages.workflow.mimic.branchRow.defaultCondition');
  return t('pages.workflow.mimic.branchRow.condition', {
    index: props.index + 1,
  });
});
const summary = computed(() => {
  if (props.decision && isDefault.value)
    return t('pages.workflow.mimic.branchRow.summaryDecisionDefault');
  if (isParallel.value)
    return t('pages.workflow.mimic.branchRow.summaryParallel');
  if (isDefault.value)
    return t('pages.workflow.mimic.branchRow.summaryDefault');
  const text = conditionSummary(props.branch.condition);
  const count = (props.branch.assignments ?? []).length;
  return count > 0
    ? t('pages.workflow.mimic.branchRow.summaryAssign', { text, count })
    : text;
});
const error = computed(() =>
  firstBranchError(editor.issues.value, props.branch.id),
);
const canUp = computed(
  () => !editor.disabled && !isDefault.value && props.index > 0,
);
const canDown = computed(
  () =>
    !editor.disabled &&
    !isDefault.value &&
    props.index < props.length - 1 &&
    !props.nextDefault,
);

function handleSelect() {
  editor.select({
    type: 'condition',
    branchId: props.branch.id,
    branchIndex: props.index,
  });
  editor.openPanelOnSelect?.();
}

function handleRemove() {
  if (editor.disabled) return;
  if (isDefault.value) {
    Modal.confirm({
      title: props.decision
        ? t('pages.workflow.mimic.branchRow.deleteElseRule')
        : t('pages.workflow.mimic.branchRow.deleteDefault'),
      content: props.decision
        ? t('pages.workflow.mimic.branchRow.deleteElseContent')
        : t('pages.workflow.mimic.branchRow.deleteDefaultContent'),
      okText: t('pages.common.delete'),
      okType: 'danger',
      cancelText: t('pages.common.cancel'),
      onOk: () => editor.removeCondition(props.branch.id),
    });
    return;
  }
  editor.removeCondition(props.branch.id);
}

function handleMove(delta: number) {
  if (editor.disabled) return;
  editor.moveBranch(props.branch.id, delta);
}
</script>

<template>
  <div
    class="rounded-md border transition-colors"
    :class="[
      isDefault
        ? 'border-border/60 bg-muted/40 border-dashed'
        : 'border-border/70',
      selected ? 'ring-primary/30 ring-1' : '',
      mode === 'lane' ? 'flex h-full min-h-[140px] flex-col' : '',
    ]"
  >
    <!-- 横向泳道列头：两行紧凑布局，避免 280px 宽度内操作按钮溢出 -->
    <div
      v-if="mode === 'lane'"
      class="flex cursor-pointer flex-col gap-1 rounded-t-md px-2 py-1.5"
      :class="[selected ? 'bg-primary/5' : 'hover:bg-muted/40']"
      role="button"
      tabindex="0"
      @click="handleSelect"
      @keydown.enter="handleSelect"
    >
      <div class="flex items-center gap-1">
        <Button
          type="text"
          size="small"
          class="!size-5 !p-0"
          :aria-label="
            expanded
              ? $t('pages.workflow.mimic.branchRow.collapse')
              : $t('pages.workflow.mimic.branchRow.expand')
          "
          @click.stop="expanded = !expanded"
        >
          <template #icon>
            <DownOutlined v-if="expanded" class="text-xs" />
            <RightOutlined v-else class="text-xs" />
          </template>
        </Button>
        <span class="min-w-0 truncate text-xs font-medium">{{ title }}</span>
        <span
          class="bg-muted text-muted-foreground shrink-0 rounded px-1 text-[11px] leading-4"
        >
          {{
            decision
              ? $t('pages.workflow.mimic.branchRow.matchOrder', {
                  index: index + 1,
                })
              : $t('pages.workflow.mimic.branchRow.priority', {
                  index: index + 1,
                })
          }}
        </span>
        <div class="flex-1" />
        <Tooltip v-if="error" :title="error">
          <ExclamationCircleFilled class="shrink-0 text-red-500" />
        </Tooltip>
      </div>
      <div class="flex items-center gap-1.5">
        <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
          {{ summary }}
        </span>
        <span class="text-muted-foreground shrink-0 text-xs">
          {{
            $t('pages.workflow.mimic.branchRow.steps', {
              count: branch.steps.length,
            })
          }}
        </span>
        <template v-if="!editor.disabled">
          <Tooltip :title="$t('pages.workflow.mimic.branchRow.moveForward')">
            <Button
              type="text"
              size="small"
              class="!size-5 !p-0"
              :aria-label="$t('pages.workflow.mimic.branchRow.moveForward')"
              :disabled="!canUp"
              @click.stop="handleMove(-1)"
            >
              <template #icon><UpOutlined class="text-xs" /></template>
            </Button>
          </Tooltip>
          <Tooltip :title="$t('pages.workflow.mimic.branchRow.moveBackward')">
            <Button
              type="text"
              size="small"
              class="!size-5 !p-0"
              :aria-label="$t('pages.workflow.mimic.branchRow.moveBackward')"
              :disabled="!canDown"
              @click.stop="handleMove(1)"
            >
              <template #icon><DownOutlined class="text-xs" /></template>
            </Button>
          </Tooltip>
          <Tooltip :title="$t('pages.workflow.mimic.branchRow.deleteBranch')">
            <Button
              type="text"
              danger
              size="small"
              class="!size-5 !p-0"
              :aria-label="$t('pages.workflow.mimic.branchRow.deleteBranch')"
              @click.stop="handleRemove"
            >
              <template #icon><DeleteOutlined class="text-xs" /></template>
            </Button>
          </Tooltip>
        </template>
      </div>
    </div>

    <!-- 纵向优先级行头 -->
    <div
      v-else
      class="flex cursor-pointer items-center gap-1.5 rounded-t-md px-2 py-1.5"
      :class="[selected ? 'bg-primary/5' : 'hover:bg-muted/40']"
      role="button"
      tabindex="0"
      @click="handleSelect"
      @keydown.enter="handleSelect"
    >
      <Button
        type="text"
        size="small"
        class="!size-5 !p-0"
        :aria-label="
          expanded
            ? $t('pages.workflow.mimic.branchRow.collapse')
            : $t('pages.workflow.mimic.branchRow.expand')
        "
        @click.stop="expanded = !expanded"
      >
        <template #icon>
          <DownOutlined v-if="expanded" class="text-xs" />
          <RightOutlined v-else class="text-xs" />
        </template>
      </Button>
      <span class="shrink-0 text-xs font-medium whitespace-nowrap">
        {{ title }}
      </span>
      <span
        class="bg-muted text-muted-foreground shrink-0 rounded px-1 text-[11px] leading-4"
      >
        {{
          decision
            ? $t('pages.workflow.mimic.branchRow.matchOrder', {
                index: index + 1,
              })
            : $t('pages.workflow.mimic.branchRow.priority', {
                index: index + 1,
              })
        }}
      </span>
      <span class="text-muted-foreground min-w-0 flex-1 truncate text-xs">
        {{ summary }}
      </span>
      <Tooltip v-if="error" :title="error">
        <ExclamationCircleFilled class="shrink-0 text-red-500" />
      </Tooltip>
      <span class="text-muted-foreground shrink-0 text-xs">
        {{
          $t('pages.workflow.mimic.branchRow.steps', {
            count: branch.steps.length,
          })
        }}
      </span>
      <template v-if="!editor.disabled">
        <Tooltip :title="$t('pages.workflow.mimic.branchRow.moveUp')">
          <Button
            type="text"
            size="small"
            class="!size-6 !p-0"
            :aria-label="$t('pages.workflow.mimic.branchRow.moveUp')"
            :disabled="!canUp"
            @click.stop="handleMove(-1)"
          >
            <template #icon><UpOutlined class="text-xs" /></template>
          </Button>
        </Tooltip>
        <Tooltip :title="$t('pages.workflow.mimic.branchRow.moveDown')">
          <Button
            type="text"
            size="small"
            class="!size-6 !p-0"
            :aria-label="$t('pages.workflow.mimic.branchRow.moveDown')"
            :disabled="!canDown"
            @click.stop="handleMove(1)"
          >
            <template #icon><DownOutlined class="text-xs" /></template>
          </Button>
        </Tooltip>
        <Tooltip :title="$t('pages.workflow.mimic.branchRow.deleteBranch')">
          <Button
            type="text"
            danger
            size="small"
            class="!size-6 !p-0"
            :aria-label="$t('pages.workflow.mimic.branchRow.deleteBranch')"
            @click.stop="handleRemove"
          >
            <template #icon><DeleteOutlined class="text-xs" /></template>
          </Button>
        </Tooltip>
      </template>
    </div>

    <div
      v-show="expanded"
      class="border-border/70 border-t px-2 py-2"
      :class="mode === 'lane' ? 'min-h-[92px] flex-1' : ''"
    >
      <div v-if="error" class="mb-1 text-xs text-red-500">{{ error }}</div>
      <slot />
    </div>
  </div>
</template>
