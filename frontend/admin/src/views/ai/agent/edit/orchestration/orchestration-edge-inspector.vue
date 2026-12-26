<script lang="ts" setup>
import type { AiEdgeKind } from '@mud/contracts/ai';

import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';
import type {BranchConditionForm} from './workflow-graph-model';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { DeleteOutlined } from '@antdv-next/icons';
import { FormItem, Input, InputNumber, Select, Switch } from 'antdv-next';

import {
  
  parseBranchCondition,
  serializeBranchCondition
} from './workflow-graph-model';
import { isGateType } from './workflow-node-style';

defineOptions({ name: 'OrchestrationEdgeInspector' });

const props = defineProps<{ editor: WorkflowEditorApi }>();

const { t } = useI18n();

const index = computed(() => props.editor.selectedEdgeIndex.value);
const edge = computed(
  () => props.editor.workflow.value?.edges?.[index.value] ?? null,
);
const sourceNode = computed(
  () =>
    props.editor.workflow.value?.nodes.find(
      (node) => node.nodeId === edge.value?.from,
    ) ?? null,
);
const sourceType = computed(() => sourceNode.value?.type ?? '');
const isGate = computed(() => isGateType(sourceType.value));

const kindOptions = computed(() =>
  isGate.value
    ? props.editor.edgeKindOptions.value.filter(
        (item) => item.value === 'branch',
      )
    : props.editor.edgeKindOptions.value.filter(
        (item) => item.value !== 'branch',
      ),
);

const conditionForm = computed(() =>
  parseBranchCondition(sourceType.value, edge.value?.condition),
);

const scalarValue = computed(() =>
  'value' in conditionForm.value ? conditionForm.value.value : '',
);
const bandRange = computed(() =>
  conditionForm.value.kind === 'band'
    ? conditionForm.value
    : { min: '0', max: '' },
);

const referenceRoots = computed(() => {
  const outgoing = edge.value?.from;
  const incomingIds = (props.editor.workflow.value?.edges ?? [])
    .filter((item) => item.to === outgoing)
    .map((item) => item.from);
  const variableNames = Object.keys(
    props.editor.workflow.value?.variables ?? {},
  );
  return [
    ...new Set([...variableNames, ...incomingIds, 'index', 'item', 'sys']),
  ];
});

function patch(patchValue: Partial<NonNullable<typeof edge.value>>) {
  if (edge.value) {
    props.editor.updateEdge(index.value, patchValue);
  }
}

function commitCondition(next: BranchConditionForm) {
  patch({ condition: serializeBranchCondition(sourceType.value, next) });
}

function toggleDefault(checked: unknown) {
  if (checked) {
    patch({ condition: null });
    return;
  }
  const starter: Record<string, BranchConditionForm> = {
    Switch: { isDefault: false, kind: 'eq', value: '' },
    Categorize: { isDefault: false, kind: 'kw', value: '' },
    Scored: { isDefault: false, kind: 'band', min: '0', max: '' },
  };
  const preset = starter[sourceType.value] ?? {
    isDefault: false as const,
    kind: 'expr' as const,
    value: '',
  };
  commitCondition(preset);
}

function updateScalarValue(value: unknown) {
  const current = conditionForm.value;
  commitCondition({
    isDefault: false,
    kind: current.kind === 'kw' ? 'kw' : current.kind === 'eq' ? 'eq' : 'expr',
    value: String(value ?? ''),
  });
}

function updateBand(min: unknown, max: unknown) {
  commitCondition({
    isDefault: false,
    kind: 'band',
    min: min === null || min === undefined ? '' : String(min),
    max: max === null || max === undefined ? '' : String(max),
  });
}

function insertReference(root: string) {
  const prev = scalarValue.value;
  commitCondition({
    isDefault: false,
    kind: 'expr',
    value: prev ? `${prev} ${root}` : root,
  });
}
</script>

<template>
  <div v-if="edge" class="space-y-4">
    <div class="grid grid-cols-2 gap-2.5">
      <FormItem
        layout="vertical"
        class="mb-0"
        :label="t('pages.ai.agent.edgeFrom')"
      >
        <Select
          :value="edge.from"
          :options="editor.nodeOptions.value"
          show-search
          option-filter-prop="label"
          @update:value="patch({ from: String($event) })"
        />
      </FormItem>
      <FormItem
        layout="vertical"
        class="mb-0"
        :label="t('pages.ai.agent.edgeTo')"
      >
        <Select
          :value="edge.to"
          :options="editor.nodeOptions.value"
          show-search
          option-filter-prop="label"
          @update:value="patch({ to: String($event) })"
        />
      </FormItem>
    </div>

    <FormItem
      layout="vertical"
      class="mb-0"
      :label="t('pages.ai.agent.edgeKind')"
    >
      <Select
        :value="edge.kind"
        :options="kindOptions"
        @update:value="patch({ kind: $event as AiEdgeKind })"
      />
      <div v-if="isGate" class="text-muted-foreground mt-1 text-[11px]">
        {{ t('pages.ai.agent.orchGateKindHint') }}
      </div>
    </FormItem>

    <template v-if="edge.kind === 'branch'">
      <div
        class="flex items-center justify-between rounded-md border px-3 py-2"
      >
        <span class="text-xs font-medium">{{
          t('pages.ai.agent.orchConditionModeDefault')
        }}</span>
        <Switch
          :checked="conditionForm.isDefault"
          @update:checked="toggleDefault"
        />
      </div>

      <template v-if="!conditionForm.isDefault">
        <FormItem
          v-if="sourceType === 'Condition'"
          layout="vertical"
          class="mb-0"
          :label="t('pages.ai.agent.orchExprLabel')"
          :tooltip="t('pages.ai.agent.orchExprHint')"
        >
          <Input.TextArea
            :value="scalarValue"
            :rows="3"
            :placeholder="t('pages.ai.agent.orchExprPlaceholder')"
            @update:value="updateScalarValue"
          />
          <div v-if="referenceRoots.length > 0" class="mt-2">
            <div class="text-muted-foreground mb-1 text-[11px]">
              {{ t('pages.ai.agent.orchInsertReference') }}
            </div>
            <div class="flex flex-wrap gap-1">
              <button
                v-for="root in referenceRoots"
                :key="root"
                type="button"
                class="border-border hover:border-primary hover:text-primary bg-muted/40 rounded border px-1.5 py-0.5 font-mono text-[10px]"
                @click="insertReference(root)"
              >
                {{ root }}
              </button>
            </div>
          </div>
        </FormItem>

        <FormItem
          v-else-if="sourceType === 'Switch'"
          layout="vertical"
          class="mb-0"
          :label="t('pages.ai.agent.orchSwitchValueLabel')"
        >
          <Input
            :value="scalarValue"
            :placeholder="t('pages.ai.agent.orchSwitchValuePlaceholder')"
            @update:value="updateScalarValue"
          />
        </FormItem>

        <FormItem
          v-else-if="sourceType === 'Categorize'"
          layout="vertical"
          class="mb-0"
          :label="t('pages.ai.agent.orchKwLabel')"
        >
          <Input
            :value="scalarValue"
            :placeholder="t('pages.ai.agent.orchKwPlaceholder')"
            @update:value="updateScalarValue"
          />
        </FormItem>

        <FormItem
          v-else-if="sourceType === 'Scored'"
          layout="vertical"
          class="mb-0"
          :label="t('pages.ai.agent.orchBandMinLabel')"
        >
          <div class="flex items-center gap-2">
            <InputNumber
              :value="Number(bandRange.min) || 0"
              class="w-full"
              @update:value="updateBand($event, bandRange.max)"
            />
            <span class="text-muted-foreground text-xs">~</span>
            <InputNumber
              :value="bandRange.max === '' ? null : Number(bandRange.max)"
              class="w-full"
              :placeholder="t('pages.ai.agent.orchBandMaxLabel')"
              @update:value="updateBand(bandRange.min, $event)"
            />
          </div>
          <div class="text-muted-foreground mt-1 text-[11px]">
            {{ t('pages.ai.agent.orchBandMaxLabel') }}
          </div>
        </FormItem>

        <div class="bg-muted/60 rounded-md px-2.5 py-2 text-[11px]">
          <div class="text-muted-foreground mb-1">
            {{ t('pages.ai.agent.orchConditionPreview') }}
          </div>
          <code class="font-mono break-all">{{ edge.condition }}</code>
        </div>
      </template>
    </template>

    <FormItem
      v-if="edge.kind === 'fan_in'"
      layout="vertical"
      class="mb-0"
      :label="t('pages.ai.agent.edgeDataFrom')"
      :tooltip="t('pages.ai.agent.edgeDataFromExtra')"
    >
      <Select
        :value="edge.dataFrom ?? undefined"
        allow-clear
        :options="editor.nodeOptions.value"
        @update:value="patch({ dataFrom: $event ? String($event) : null })"
      />
    </FormItem>

    <a-button block danger size="small" @click="editor.removeEdge(index)">
      <template #icon>
        <DeleteOutlined />
      </template>
      {{ t('pages.ai.agent.edgeRemove') }}
    </a-button>
  </div>
</template>
