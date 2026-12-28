<script setup lang="ts">
import type { FlowIssue } from '@mud/workflow/core';

import { computed } from 'vue';

import {
  ExclamationCircleFilled,
  InfoCircleOutlined,
  WarningFilled,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  groupIssues,
  issueFieldLabelKey,
  issueLocationLabel,
} from '@mud/workflow/core';
import { Button, Drawer } from 'antdv-next';

defineOptions({ name: 'ProblemDrawer' });

const props = withDefaults(
  defineProps<{
    issues?: FlowIssue[];
    open?: boolean;
    staleCount?: number;
  }>(),
  { open: false, issues: () => [], staleCount: 0 },
);

const emit = defineEmits<{
  close: [];
  fix: [];
  locate: [issue: FlowIssue];
  revalidate: [];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const groups = computed(() => groupIssues(props.issues));
const total = computed(() => props.issues.length);

const sections = computed(() => [
  {
    key: 'flow',
    label: t('pages.workflow.mimic.problemDrawer.flow'),
    items: groups.value.flow,
  },
  {
    key: 'nodes',
    label: t('pages.workflow.mimic.problemDrawer.nodes'),
    items: groups.value.nodes,
  },
  {
    key: 'conditions',
    label: t('pages.workflow.mimic.problemDrawer.conditions'),
    items: groups.value.conditions,
  },
]);

function iconOf(issue: FlowIssue) {
  if (issue.level === 'error') return ExclamationCircleFilled;
  if (issue.level === 'warning') return WarningFilled;
  return InfoCircleOutlined;
}

function colorOf(issue: FlowIssue): string {
  if (issue.level === 'error') return 'text-red-500';
  if (issue.level === 'warning') return 'text-amber-500';
  return 'text-blue-500';
}

/** 技术字段名转业务文案；未登记时回退原值。 */
function fieldText(issue: FlowIssue): string {
  const key = issueFieldLabelKey(issue.field);
  if (!key) return issue.field ?? '';
  return t(`pages.workflow.mimic.problemDrawer.fields.${key}`);
}
</script>

<template>
  <Drawer
    :open="open"
    placement="right"
    :title="$t('pages.workflow.mimic.problemDrawer.title')"
    :width="360"
    @close="emit('close')"
  >
    <div class="flex h-full flex-col gap-3">
      <div class="flex items-center justify-between gap-2">
        <span class="text-muted-foreground text-xs">
          {{
            $t('pages.workflow.mimic.problemDrawer.summary', {
              total,
              errors: groups.errorCount,
            })
          }}
        </span>
        <Button size="small" @click="emit('revalidate')">{{
          $t('pages.workflow.mimic.problemDrawer.revalidate')
        }}</Button>
      </div>

      <div
        v-if="props.staleCount > 0"
        class="flex items-center justify-between gap-2 rounded border border-red-200 bg-red-50 px-2 py-1.5"
      >
        <span class="text-xs text-red-600">
          {{
            $t('pages.workflow.mimic.staleRefs.summary', {
              count: props.staleCount,
            })
          }}
        </span>
        <Button size="small" type="primary" @click="emit('fix')">
          {{ $t('pages.workflow.mimic.staleRefs.fix') }}
        </Button>
      </div>

      <div
        v-if="total === 0"
        class="text-muted-foreground py-8 text-center text-sm"
      >
        {{ $t('pages.workflow.mimic.problemDrawer.empty') }}
      </div>

      <div v-else class="flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
        <section
          v-for="section in sections"
          v-show="section.items.length > 0"
          :key="section.key"
          class="flex flex-col gap-1"
        >
          <div class="text-muted-foreground text-xs font-medium">
            {{
              $t('pages.workflow.mimic.problemDrawer.section', {
                label: section.label,
                count: section.items.length,
              })
            }}
          </div>
          <button
            v-for="(issue, index) in section.items"
            :key="`${section.key}-${index}`"
            type="button"
            class="hover:bg-muted/60 flex items-start gap-2 rounded px-2 py-1.5 text-left"
            @click="emit('locate', issue)"
          >
            <component
              :is="iconOf(issue)"
              class="mt-0.5 shrink-0 text-xs"
              :class="colorOf(issue)"
            />
            <span class="min-w-0 flex-1">
              <span
                class="block text-xs"
                :class="issue.level === 'error' ? 'text-red-600' : ''"
              >
                {{ issue.message }}
              </span>
              <span class="text-muted-foreground block text-[11px]">
                {{ issueLocationLabel(issue) }}
                <template v-if="issue.field">
                  · {{ fieldText(issue) }}</template
                >
              </span>
            </span>
          </button>
        </section>
      </div>
    </div>
  </Drawer>
</template>
