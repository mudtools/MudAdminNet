<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import { DeleteOutlined, DownOutlined, PlusOutlined } from '@antdv-next/icons';
import { FormItem, Input, InputNumber, Select, Switch } from 'antdv-next';

defineOptions({ name: 'OrchestrationOverview' });

const props = defineProps<{ editor: WorkflowEditorApi }>();

const emit = defineEmits<{ focusNode: [nodeId: string] }>();

const { t } = useI18n();
const varsExpanded = ref(false);

const nodeCount = computed(
  () => props.editor.workflow.value?.nodes?.length ?? 0,
);
const edgeCount = computed(
  () => props.editor.workflow.value?.edges?.length ?? 0,
);

const variableRows = computed(() =>
  Object.entries(props.editor.workflow.value?.variables ?? {}).map(
    ([key, item]) => ({
      key,
      type: item?.type || 'string',
      value: item?.value,
    }),
  ),
);

const typeOptions = ['string', 'number', 'boolean', 'json'].map((value) => ({
  label: value,
  value,
}));

function writeVariables(
  next: Record<string, { type?: string; value?: unknown }>,
) {
  const dsl = props.editor.workflow.value;
  if (dsl) {
    dsl.variables = next;
  }
}

function addVariable() {
  varsExpanded.value = true;
  const current = { ...(props.editor.workflow.value?.variables ?? {}) };
  let index = Object.keys(current).length + 1;
  let key = `var_${index}`;
  while (key in current) {
    index += 1;
    key = `var_${index}`;
  }
  current[key] = { type: 'string', value: '' };
  writeVariables(current);
}

function removeVariable(key: string) {
  const current = Object.fromEntries(
    Object.entries(props.editor.workflow.value?.variables ?? {}).filter(
      ([itemKey]) => itemKey !== key,
    ),
  );
  writeVariables(current);
}

function changeType(key: string, type: unknown) {
  const current = { ...(props.editor.workflow.value?.variables ?? {}) };
  const nextType = String(type);
  const value = nextType === 'number' ? 0 : nextType === 'boolean' ? false : '';
  current[key] = { type: nextType, value };
  writeVariables(current);
}

function changeValue(key: string, value: unknown) {
  const current = { ...(props.editor.workflow.value?.variables ?? {}) };
  current[key] = { type: current[key]?.type ?? 'string', value };
  writeVariables(current);
}

function commitJsonValue(key: string, raw: string) {
  try {
    changeValue(key, JSON.parse(raw));
  } catch {
    changeValue(key, raw);
  }
}

function locateIssue(nodeId: string) {
  if (!nodeId) {
    return;
  }
  props.editor.selectNode(nodeId);
  emit('focusNode', nodeId);
}
</script>

<template>
  <div class="space-y-3">
    <div>
      <div class="text-xs font-semibold">
        {{ t('pages.ai.agent.orchGraphOverviewTitle') }}
      </div>
      <div class="text-muted-foreground mt-0.5 text-[11px]">
        {{
          t('pages.ai.agent.orchGraphSummary', {
            nodes: nodeCount,
            edges: edgeCount,
          })
        }}
      </div>
    </div>

    <div
      v-if="editor.compileError.value || editor.issues.value.length > 0"
      class="space-y-2"
    >
      <div
        v-if="editor.compileError.value"
        class="rounded-md border border-red-300 bg-red-50 px-2.5 py-2 text-xs text-red-600 dark:bg-red-950/30"
      >
        {{ editor.compileError.value }}
      </div>
      <div
        v-if="editor.issues.value.length > 0"
        class="max-h-48 space-y-1 overflow-y-auto"
      >
        <button
          v-for="(issue, index) in editor.issues.value"
          :key="`${issue.nodeId}-${issue.field}-${index}`"
          type="button"
          class="hover:border-primary w-full cursor-pointer rounded border border-red-200 bg-red-500/5 px-2 py-1.5 text-left text-[11px]"
          @click="locateIssue(issue.nodeId)"
        >
          <span class="font-mono font-semibold"
            >{{ issue.nodeId || '-' }} · {{ issue.field }}</span
          >
          <span class="text-muted-foreground block">{{ issue.message }}</span>
        </button>
      </div>
    </div>

    <div class="border-t pt-2.5">
      <div class="mb-1.5 flex items-center justify-between gap-2">
        <button
          type="button"
          class="inline-flex cursor-pointer items-center gap-1.5 text-xs font-semibold"
          @click="varsExpanded = !varsExpanded"
        >
          <DownOutlined
            class="text-muted-foreground text-[10px] transition-transform"
            :class="varsExpanded ? '' : '-rotate-90'"
          />
          {{ t('pages.ai.agent.variablesTitle') }}
          <span class="text-muted-foreground font-normal">
            ({{ variableRows.length }})
          </span>
        </button>
        <a-button size="small" type="dashed" @click="addVariable">
          <template #icon>
            <PlusOutlined />
          </template>
          {{ t('pages.ai.agent.orchVariableAdd') }}
        </a-button>
      </div>
      <div v-show="varsExpanded">
        <div class="text-muted-foreground mb-2.5 text-[11px] leading-4">
          {{ t('pages.ai.agent.orchVariablesEditableHint') }}
        </div>
        <div class="space-y-2.5">
          <div
            v-for="row in variableRows"
            :key="row.key"
            class="rounded-md border p-2"
          >
            <div class="mb-1.5 flex items-center gap-1.5">
              <span
                class="min-w-0 flex-1 truncate font-mono text-xs font-medium"
                >{{ row.key }}</span
              >
              <Select
                class="w-24"
                size="small"
                :value="row.type"
                :options="typeOptions"
                @update:value="changeType(row.key, $event)"
              />
              <a-button
                size="small"
                type="text"
                danger
                :title="t('pages.ai.agent.nodeDelete')"
                @click="removeVariable(row.key)"
              >
                <template #icon>
                  <DeleteOutlined class="text-xs" />
                </template>
              </a-button>
            </div>
            <FormItem layout="vertical" class="mb-0">
              <Switch
                v-if="row.type === 'boolean'"
                :checked="Boolean(row.value)"
                @update:checked="changeValue(row.key, $event)"
              />
              <InputNumber
                v-else-if="row.type === 'number'"
                style="width: 100%"
                :value="Number(row.value) || 0"
                @update:value="changeValue(row.key, Number($event))"
              />
              <Input
                v-else-if="row.type === 'json'"
                size="small"
                :default-value="JSON.stringify(row.value ?? null)"
                :placeholder="t('pages.ai.agent.orchJsonPlaceholder')"
                @blur="
                  commitJsonValue(
                    row.key,
                    ($event.target as HTMLInputElement).value,
                  )
                "
              />
              <Input
                v-else
                size="small"
                :value="String(row.value ?? '')"
                @update:value="changeValue(row.key, String($event))"
              />
            </FormItem>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
