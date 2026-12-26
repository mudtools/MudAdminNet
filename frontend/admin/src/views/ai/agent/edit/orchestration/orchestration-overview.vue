<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { DeleteOutlined, PlusOutlined } from '@antdv-next/icons';
import { FormItem, Input, InputNumber, Select, Switch } from 'antdv-next';

defineOptions({ name: 'OrchestrationOverview' });

const props = defineProps<{ editor: WorkflowEditorApi }>();

const emit = defineEmits<{ focusNode: [nodeId: string] }>();

const { t } = useI18n();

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
  const current = { ...(props.editor.workflow.value?.variables ?? {}) };
  delete current[key];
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

const shortHash = computed(() => {
  const hash = props.editor.lastResult.value?.semanticHash;
  return hash ? hash.slice(0, 14) : '';
});
</script>

<template>
  <div class="space-y-4">
    <div class="grid grid-cols-2 gap-2.5">
      <div class="bg-muted/30 rounded-lg border px-3 py-2">
        <div class="text-muted-foreground text-[11px]">
          {{ t('pages.ai.agent.orchNodeCountLabel') }}
        </div>
        <div class="mt-0.5 text-lg font-semibold">
          {{ editor.workflow.value?.nodes?.length ?? 0 }}
        </div>
      </div>
      <div class="bg-muted/30 rounded-lg border px-3 py-2">
        <div class="text-muted-foreground text-[11px]">
          {{ t('pages.ai.agent.orchEdgeCountLabel') }}
        </div>
        <div class="mt-0.5 text-lg font-semibold">
          {{ editor.workflow.value?.edges?.length ?? 0 }}
        </div>
      </div>
    </div>

    <div>
      <div class="mb-2 flex items-center justify-between text-xs font-semibold">
        <span>{{ t('pages.ai.agent.compileTitle') }}</span>
        <a-button
          size="small"
          type="link"
          class="px-0"
          :loading="editor.compiling.value"
          @click="editor.compile()"
        >
          {{ t('pages.ai.agent.compileAction') }}
        </a-button>
      </div>
      <div
        v-if="editor.compileError.value"
        class="rounded-md border border-red-300 bg-red-50 px-2.5 py-2 text-xs text-red-600 dark:bg-red-950/30"
      >
        {{ editor.compileError.value }}
      </div>
      <div
        v-else-if="editor.issues.value.length > 0"
        class="max-h-48 space-y-1 overflow-y-auto"
      >
        <button
          v-for="(issue, index) in editor.issues.value"
          :key="`${issue.nodeId}-${issue.field}-${index}`"
          type="button"
          class="hover:border-primary w-full rounded border border-red-200 bg-red-500/5 px-2 py-1.5 text-left text-[11px]"
          @click="locateIssue(issue.nodeId)"
        >
          <span class="font-mono font-semibold"
            >{{ issue.nodeId || '-' }} · {{ issue.field }}</span
          >
          <span class="text-muted-foreground block">{{ issue.message }}</span>
        </button>
      </div>
      <div
        v-else-if="editor.lastResult.value?.success"
        class="rounded-md border border-emerald-200 bg-emerald-500/5 px-2.5 py-2 text-xs text-emerald-600"
      >
        {{ t('pages.ai.agent.orchCompilePassedShort') }}
        <span
          v-if="shortHash"
          class="text-muted-foreground ml-1 font-mono text-[10px]"
          >#{{ shortHash }}</span
        >
      </div>
      <div
        v-else
        class="text-muted-foreground bg-muted/40 rounded-md px-2.5 py-2 text-xs leading-5"
      >
        {{ t('pages.ai.agent.orchNoValidateHint') }}
      </div>
    </div>

    <div class="border-t pt-3">
      <div class="mb-1.5 flex items-center justify-between">
        <span class="text-xs font-semibold">{{
          t('pages.ai.agent.variablesTitle')
        }}</span>
        <a-button size="small" type="dashed" @click="addVariable">
          <template #icon>
            <PlusOutlined />
          </template>
          {{ t('pages.ai.agent.orchVariableAdd') }}
        </a-button>
      </div>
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

    <div
      class="text-muted-foreground bg-muted/40 rounded-md p-2.5 text-[11px] leading-5"
    >
      <div class="text-foreground mb-1 font-medium">
        {{ t('pages.ai.agent.orchDesignerTipsTitle') }}
      </div>
      <div>· {{ t('pages.ai.agent.orchTipDrag') }}</div>
      <div>· {{ t('pages.ai.agent.orchTipZoom') }}</div>
      <div>· {{ t('pages.ai.agent.orchTipShortcut') }}</div>
    </div>
  </div>
</template>
