<script setup lang="ts">
import type { WorkflowSimulationResult } from '@/api/workflow/definition';
import type { FlowDocument, FlowStep } from '@mud/workflow/core';

import { computed, ref, watch } from 'vue';

import { workflowDefinitionSimulate } from '@/api/workflow/definition';
import {
  decodeConditionAst,
  SYSTEM_VARIABLES,
  walkConditionAst,
} from '@mud/workflow/core';
import { Button, Drawer, Input, Spin, Tag } from 'antdv-next';

defineOptions({ name: 'SimulateDrawer' });

const props = withDefaults(
  defineProps<{
    definitionId?: null | string;
    document?: FlowDocument | null;
    open: boolean;
  }>(),
  { definitionId: null, document: null },
);

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

interface VariableRow {
  key: string;
  value: string;
}

const variables = ref<VariableRow[]>([]);
const loading = ref(false);
const result = ref<null | WorkflowSimulationResult>(null);

const KIND_COLOR: Record<string, string> = {
  approval: 'orange',
  cc: 'blue',
  recipient: 'cyan',
  automation: 'purple',
  subProcess: 'geekblue',
};

const ACTION_LABEL: Record<string, string> = {
  apply: '发起',
  approve: '办理',
  cc: '抄送',
  automation: '自动化',
  branch: '分支',
  end: '结束',
};

const kindLabel = computed(() => (kind?: null | string) => {
  switch (kind) {
    case 'automation': {
      return '自动化';
    }
    case 'cc': {
      return '抄送人';
    }
    case 'recipient': {
      return '办理人';
    }
    case 'subProcess': {
      return '子流程';
    }
    default: {
      return '审批人';
    }
  }
});

function collectExpressionKeys(expression: string, target: Set<string>) {
  const keywords = new Set([
    'and',
    'default',
    'eq',
    'false',
    'ge',
    'gt',
    'le',
    'lt',
    'ne',
    'not',
    'null',
    'or',
    'snel',
    'spel',
    'true',
  ]);
  const withoutStrings = expression.replace(
    /'(?:\\.|[^'\\])*'|"(?:\\.|[^"\\])*"/g,
    ' ',
  );
  for (const match of withoutStrings.matchAll(
    /[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*/g,
  )) {
    const word = match[0];
    const rest = withoutStrings.slice(match.index + word.length);
    if (!keywords.has(word.toLowerCase()) && !/^\s*\(/.test(rest)) {
      target.add(word);
    }
  }
}

function collectKeys(steps: FlowStep[], target: Set<string>) {
  const scan = (condition?: string) => {
    if (!condition) return;
    const decoded = decodeConditionAst(condition);
    if (decoded.ast) {
      walkConditionAst(decoded.ast, (comparison) => {
        target.add(comparison.field);
      });
      return;
    }
    const comparison = condition.match(/^(?:eq|ne|gt|ge|lt|le)@@([^|]+)\|/);
    if (comparison) {
      target.add(comparison[1]!.trim());
      return;
    }
    if (condition.startsWith('default@@')) {
      target.add(condition.slice('default@@'.length).trim());
      return;
    }
    collectExpressionKeys(condition.replace(/^(?:spel|snel)@@/, ''), target);
  };
  for (const step of steps) {
    if (step.kind === 'branch') {
      for (const branch of step.branches) {
        scan(branch.condition);
        for (const assignment of branch.assignments ?? []) {
          collectExpressionKeys(assignment.expression, target);
        }
        collectKeys(branch.steps, target);
      }
    }
  }
}

function resetVariables() {
  const keys = new Set<string>();
  if (props.document) collectKeys(props.document.steps, keys);
  const ordered = [
    ...keys,
    ...SYSTEM_VARIABLES.filter((item) => !keys.has(item.value)).map(
      (item) => item.value,
    ),
  ];
  variables.value = ordered.map((key) => ({ key, value: '' }));
}

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    result.value = null;
    // 每次打开都按最新流程重建，避免沿用上一版或上次填写的变量。
    resetVariables();
  },
  { immediate: true },
);

function addVariable() {
  variables.value.push({ key: '', value: '' });
}

function removeVariable(index: number) {
  variables.value.splice(index, 1);
}

function coerce(value: string): unknown {
  const text = value.trim();
  if (text === 'true') return true;
  if (text === 'false') return false;
  if (text !== '' && !Number.isNaN(Number(text))) return Number(text);
  return text;
}

function assignPath(
  target: Record<string, unknown>,
  path: string,
  value: unknown,
) {
  const segments = path.split('.').filter(Boolean);
  if (segments.length === 0) return;
  let current = target;
  for (const segment of segments.slice(0, -1)) {
    const next = current[segment];
    if (next && typeof next === 'object' && !Array.isArray(next)) {
      current = next as Record<string, unknown>;
    } else {
      const created: Record<string, unknown> = {};
      current[segment] = created;
      current = created;
    }
  }
  current[segments.at(-1) as string] = value;
}

async function run() {
  if (!props.definitionId) {
    window.message?.warning('请先保存流程后再模拟运行');
    return;
  }
  const vars: Record<string, unknown> = {};
  const formData: Record<string, unknown> = {};
  for (const row of variables.value) {
    const key = row.key.trim();
    if (!key) continue;
    if (key.startsWith('formData.')) {
      assignPath(formData, key.slice('formData.'.length), coerce(row.value));
      continue;
    }
    vars[key] = coerce(row.value);
  }
  if (Object.keys(formData).length > 0) vars.formData = formData;
  loading.value = true;
  try {
    result.value = await workflowDefinitionSimulate(props.definitionId, vars);
  } catch (error) {
    window.message?.error(
      error instanceof Error ? error.message : '模拟运行失败',
    );
  } finally {
    loading.value = false;
  }
}

function approverText(step: {
  approvers?: { nickName?: null | string; userId: number | string }[];
}): string {
  const list = step.approvers ?? [];
  if (list.length === 0) return '—';
  return list
    .map((item) => item.nickName || String(item.userId))
    .slice(0, 5)
    .join('、');
}
</script>

<template>
  <Drawer
    :open="open"
    width="760"
    title="模拟运行"
    @update:open="(value: boolean) => emit('update:open', value)"
  >
    <div class="flex h-full min-h-0 flex-col gap-4">
      <div class="text-muted-foreground text-xs">
        只读推演：按输入变量计算路径、命中条件与办理人，不会产生真实任务。
      </div>
      <div class="flex min-h-0 flex-1 gap-4">
        <div class="flex w-[280px] shrink-0 flex-col gap-2">
          <div class="flex items-center justify-between">
            <span class="text-sm font-medium">变量</span>
            <Button size="small" type="link" @click="addVariable">
              添加变量
            </Button>
          </div>
          <div class="flex flex-col gap-1 overflow-y-auto">
            <div
              v-for="(row, index) in variables"
              :key="index"
              class="flex items-center gap-1"
            >
              <Input
                v-model:value="row.key"
                size="small"
                placeholder="变量名"
              />
              <Input v-model:value="row.value" size="small" placeholder="值" />
              <Button
                size="small"
                type="text"
                danger
                @click="removeVariable(index)"
              >
                ×
              </Button>
            </div>
          </div>
          <Button type="primary" size="small" :loading="loading" @click="run">
            运行模拟
          </Button>
        </div>

        <div class="border-border min-h-0 flex-1 overflow-y-auto border-l pl-4">
          <Spin :spinning="loading">
            <div
              v-if="!result"
              class="text-muted-foreground py-8 text-center text-xs"
            >
              填写变量后点击“运行模拟”
            </div>
            <template v-else>
              <div v-if="!result.success" class="mb-3 text-xs text-red-500">
                {{ result.message || '模拟失败' }}
              </div>
              <div class="flex flex-col gap-3">
                <div
                  v-for="(step, index) in result.steps"
                  :key="`${step.nodeCode}-${index}`"
                  class="border-border rounded-md border p-2"
                >
                  <div class="flex items-center gap-2">
                    <span class="text-muted-foreground w-6 text-xs">
                      {{ index + 1 }}
                    </span>
                    <Tag
                      :color="
                        KIND_COLOR[step.nodeKind ?? 'approval'] ?? 'orange'
                      "
                    >
                      {{ kindLabel(step.nodeKind) }}
                    </Tag>
                    <span class="flex-1 truncate text-sm font-medium">
                      {{ step.nodeName || step.nodeCode }}
                    </span>
                    <span class="text-muted-foreground text-xs">
                      {{ ACTION_LABEL[step.action ?? ''] ?? step.action }}
                    </span>
                  </div>
                  <div
                    v-if="step.condition"
                    class="text-muted-foreground mt-1 text-xs"
                  >
                    条件：{{ step.condition }}
                  </div>
                  <div
                    v-if="step.action !== 'branch' && step.action !== 'end'"
                    class="text-muted-foreground mt-1 text-xs"
                  >
                    办理人：{{ approverText(step) }}
                  </div>
                  <div v-if="step.warning" class="mt-1 text-xs text-amber-600">
                    {{ step.warning }}
                  </div>
                </div>
              </div>
            </template>
          </Spin>
        </div>
      </div>
    </div>
  </Drawer>
</template>
