<script setup lang="ts">
import type {
  ChildNodeVo,
  HandlerAuthVo,
  ListenerVo,
} from '@/api/workflow/designer/model';

import type { ListenerRow } from '../../property/property-format';
import type { ApprovalStep, VoteType } from '../model/types';

import { computed, nextTick, onMounted, ref, watch } from 'vue';

import {
  handlerFeedback,
  listenerList,
  nodeExt,
} from '@/api/workflow/designer';
import { useVbenModal } from '@/components';
import { Button, Input, Modal, RadioGroup, Select, Tag } from 'antdv-next';

import HandlerSelectModal from '../../handler/handler-select-modal.vue';
import ListenerRows from '../../property/listener-rows.vue';
import NodeExtList from '../../property/node-ext-list.vue';
import {
  initExtDefaults,
  joinListenerPath,
  joinListenerType,
  parseListenerRows,
} from '../../property/property-format';
import {
  findApprovalStep,
  useFlowEditor,
} from '../composables/use-flow-editor';

defineOptions({ name: 'ApprovalNodePanel' });

const editor = useFlowEditor();
const selection = editor.selection;

const step = computed(() => {
  if (selection.value.type !== 'step') return null;
  return findApprovalStep(editor.document.value.steps, selection.value.id);
});

const stepId = computed(() => (step.value ? step.value.id : ''));

const name = computed({
  get: () => step.value?.name ?? '',
  set: (value: string) => {
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (target) target.name = value;
      },
      { historyKey: `approval.name.${id}` },
    );
  },
});

const formPath = computed({
  get: () => step.value?.formPath ?? '',
  set: (value: string) => {
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (target) target.formPath = value;
      },
      { historyKey: `approval.formPath.${id}` },
    );
  },
});

const collaborativeWay = computed({
  get: () => step.value?.collaborativeWay ?? 'or',
  set: (value: string) => {
    const id = stepId.value;
    editor.commit((draft) => {
      const target = findApprovalStep(draft.steps, id);
      if (!target) return;
      target.collaborativeWay = value as typeof target.collaborativeWay;
      if (value === 'vote' && !target.vote) {
        target.vote = { type: 'ratio', value: '50' };
      }
    });
  },
});

const voteType = computed({
  get: () => step.value?.vote?.type ?? 'ratio',
  set: (value: VoteType) => {
    const id = stepId.value;
    editor.commit((draft) => {
      const target = findApprovalStep(draft.steps, id);
      if (!target) return;
      target.vote = {
        type: value,
        value: value === 'ratio' ? '50' : value === 'expression' ? '' : '1',
      };
    });
  },
});

const voteValue = computed({
  get: () => step.value?.vote?.value ?? '',
  set: (value: string) => {
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        target.vote = {
          type: target.vote?.type ?? 'ratio',
          value,
        };
      },
      { historyKey: `approval.vote.${id}` },
    );
  },
});

const rejectTo = computed({
  get: () => step.value?.rejectTo ?? undefined,
  set: (value: string | undefined) => {
    const id = stepId.value;
    editor.commit((draft) => {
      const target = findApprovalStep(draft.steps, id);
      if (!target) return;
      if (value) target.rejectTo = value;
      else delete target.rejectTo;
    });
  },
});

const flagInput = ref('');
const listeners = ref<ListenerVo[]>([]);
const rows = ref<ListenerRow[]>([]);
const ext = ref<Record<string, any>>({});
const extList = ref<ChildNodeVo[]>([]);

const [SelectModal, selectModalApi] = useVbenModal({
  connectedComponent: HandlerSelectModal,
});

const voteTypeOptions = [
  { label: '通过率', value: 'ratio' },
  { label: '固定通过人数', value: 'passCount' },
  { label: '固定驳回人数', value: 'rejectCount' },
  { label: '表达式', value: 'expression' },
];

const flags = computed(() => step.value?.permissionFlag ?? []);
const rejectOptions = computed(() => collectPreceding(stepId.value));

function commitStep(mutator: (target: ApprovalStep) => void) {
  const id = stepId.value;
  editor.commit((draft) => {
    const target = findApprovalStep(draft.steps, id);
    if (target) mutator(target);
  });
}

function removeFlag(index: number) {
  commitStep((target) => {
    target.permissionFlag.splice(index, 1);
  });
}

function addFlag() {
  const value = flagInput.value.trim();
  if (!value) return;
  commitStep((target) => {
    target.permissionFlag.push(value);
  });
  flagInput.value = '';
}

function openSelect() {
  selectModalApi.setData({
    selected: flags.value.map((flag) => ({
      handlerName: editor.nameMap.value[flag] ?? flag,
      storageId: flag,
    })),
  });
  selectModalApi.open();
}

function handleUserSelect(selected: HandlerAuthVo[]) {
  const values = selected
    .map((row) => row.storageId)
    .filter((value): value is string => Boolean(value));
  commitStep((target) => {
    target.permissionFlag = values;
  });
}

function handleCodeBlur(event: Event) {
  const value = (event.target as HTMLInputElement).value.trim();
  const current = step.value?.id ?? '';
  if (!value || value === current) return;
  editor.renameCode(current, value);
}

function handleRemove() {
  if (!step.value) return;
  editor.remove(step.value.id);
}

// ADR-05：开启超时自动审批前二次确认（ext.timeout = ISO-8601 时长）
let lastTimeout = '';
function handleTimeoutBlur() {
  const value = String(ext.value.timeout ?? '');
  if (editor.disabled || !value || value === lastTimeout) {
    lastTimeout = value;
    return;
  }
  const previous = lastTimeout;
  Modal.confirm({
    title: '开启超时自动审批',
    content: `到达设定时长（${value}）后，系统将以 AUTO_PASS 自动通过该节点并沿审批通过跳转继续流转，无需人工办理。确认开启？`,
    okText: '确认开启',
    cancelText: '取消',
    onOk: () => {
      lastTimeout = value;
    },
    onCancel: () => {
      ext.value.timeout = previous;
    },
  });
}

/** 节点事件只读提示（W-04 / ADR-12）：设计器不提供事件编辑 UI，但保存不丢配置 */
const nodeEventLabel = computed(() => {
  const event = step.value?.event;
  if (!event?.eventType) {
    return '';
  }
  const parts = [event.eventType];
  if (event.eventName) {
    parts.push(`事件名 ${event.eventName}`);
  }
  if (event.attachedToNodeCode) {
    parts.push(`挂载于 ${event.attachedToNodeCode}`);
  }
  parts.push(event.interrupting === 'Y' ? '中断' : '非中断');
  return parts.join('，');
});

let initialized = false;

watch(
  rows,
  (value) => {
    if (!initialized) return;
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (!target) return;
        target.listenerType = joinListenerType(value) || undefined;
        target.listenerPath = joinListenerPath(value) || undefined;
      },
      { historyKey: `approval.listener.${id}` },
    );
  },
  { deep: true },
);

watch(
  ext,
  (value) => {
    if (!initialized) return;
    const id = stepId.value;
    editor.commit(
      (draft) => {
        const target = findApprovalStep(draft.steps, id);
        if (target) target.ext = { ...value };
      },
      { historyKey: `approval.ext.${id}` },
    );
  },
  { deep: true },
);

onMounted(async () => {
  const current = step.value;
  if (!current) return;
  rows.value = parseListenerRows(current.listenerType, current.listenerPath);
  if (rows.value.length === 0) rows.value = [{}];
  ext.value = { ...(current.ext ?? {}) };
  lastTimeout = String(ext.value.timeout ?? '');

  // 已选办理人名称回显（父级 nameMap 可能尚未刷新）
  const selected = current.permissionFlag.filter(Boolean);
  if (selected.length > 0) {
    try {
      const feedback = await handlerFeedback(selected);
      editor.nameMap.value = {
        ...editor.nameMap.value,
        ...Object.fromEntries(
          feedback
            .filter((item) => item.handlerName)
            .map((item) => [item.storageId, item.handlerName!]),
        ),
      };
    } catch {
      // 回显失败不影响编辑
    }
  }

  try {
    listeners.value = await listenerList();
  } catch {
    listeners.value = [];
  }
  try {
    const tabs = await nodeExt();
    extList.value = (tabs ?? []).flatMap((tab) => tab.childs ?? []);
  } catch {
    extList.value = [];
  }
  // 与经典设计器对齐（between.vue 的 initExtDefaults）：下拉/多选类扩展项未赋值时按默认勾选回填，
  // 否则 MIMIC 新建节点保存的 ext 为空，运行期要靠后端兜底才不至于只剩「通过」。
  ext.value = initExtDefaults(ext.value, extList.value);
  await nextTick();
  initialized = true;
});

function collectPreceding(
  targetId: string,
): { label: string; value: string }[] {
  const applicant = editor.document.value.applicant;
  const applicantOption = {
    label: applicant.name || '发起人',
    value: applicant.id,
  };
  if (!targetId) return [applicantOption];

  const result: { label: string; value: string }[] = [];
  function walk(
    steps: typeof editor.document.value.steps,
    acc: { label: string; value: string }[],
  ): boolean {
    for (const item of steps) {
      if (item.id === targetId) {
        result.push(...acc);
        return true;
      }
      if (item.kind === 'approval') {
        acc.push({ label: item.name, value: item.id });
        continue;
      }
      for (const branch of item.branches) {
        if (walk(branch.steps, [...acc])) return true;
      }
    }
    return false;
  }
  walk(editor.document.value.steps, [applicantOption]);
  return result.length > 0 ? result : [applicantOption];
}
</script>

<template>
  <div v-if="step" class="flex flex-col gap-4">
    <h3 class="text-sm font-semibold">审批节点</h3>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">节点名称</span>
      <Input v-model:value="name" :disabled="editor.disabled" />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">节点编码</span>
      <Input
        :value="step.id"
        :disabled="editor.disabled"
        @blur="handleCodeBlur"
      />
    </div>

    <div class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">审批人</span>
      <div class="flex flex-wrap items-center gap-1">
        <Tag
          v-for="(flag, index) in flags"
          :key="`${flag}-${index}`"
          :closable="!editor.disabled"
          @close="removeFlag(index)"
        >
          {{ editor.nameMap.value[flag] ?? flag }}
        </Tag>
        <span v-if="flags.length === 0" class="text-muted-foreground text-xs">
          未设置审批人
        </span>
      </div>
      <div v-if="!editor.disabled" class="flex gap-2">
        <Input
          v-model:value="flagInput"
          size="small"
          placeholder="如 role:2 / dept:3 / ${initiator}"
          @press-enter="addFlag"
        />
        <Button size="small" @click="addFlag">添加</Button>
        <Button size="small" type="primary" @click="openSelect">
          选择办理人
        </Button>
      </div>
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">多人审批</span>
      <RadioGroup
        v-model:value="collaborativeWay"
        :disabled="editor.disabled"
        option-type="button"
        button-style="solid"
        :options="[
          { label: '或签', value: 'or' },
          { label: '会签', value: 'countersign' },
          { label: '票签', value: 'vote' },
        ]"
      />
    </div>

    <div v-if="collaborativeWay === 'vote'" class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">票签策略</span>
      <Select
        v-model:value="voteType"
        :options="voteTypeOptions"
        :disabled="editor.disabled"
      />
      <Input
        v-model:value="voteValue"
        :disabled="editor.disabled"
        :placeholder="
          voteType === 'ratio'
            ? '通过率 0.001-100'
            : voteType === 'expression'
              ? '如 spel@@#{#pass > 1}'
              : '正整数'
        "
      />
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">驳回至</span>
      <Select
        v-model:value="rejectTo"
        :options="rejectOptions"
        :disabled="editor.disabled"
        allow-clear
        placeholder="默认为发起人"
      />
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">审批表单路径</span>
      <Input
        v-model:value="formPath"
        :disabled="editor.disabled"
        placeholder="留空则使用流程表单"
      />
    </div>

    <div
      v-if="nodeEventLabel"
      class="rounded border border-dashed px-2 py-1 text-xs opacity-70"
    >
      本节点已配置事件：{{ nodeEventLabel }}。事件配置需在流程 JSON 中维护，设计器暂不提供编辑（保存不会丢弃该配置）。
    </div>

    <div class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">监听器</span>
      <ListenerRows
        :rows="rows"
        :disabled="editor.disabled"
        :listeners="listeners"
      />
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">超时自动审批</span>
      <Input
        v-model:value="ext.timeout"
        :disabled="editor.disabled"
        placeholder="ISO-8601 时长，如 PT12H / P1D"
        @blur="handleTimeoutBlur"
      />
    </div>

    <div v-if="extList.length > 0" class="flex flex-col gap-2">
      <span class="text-muted-foreground text-xs">节点扩展属性</span>
      <NodeExtList
        v-model="ext"
        :form-list="extList"
        :disabled="editor.disabled"
      />
    </div>

    <Button v-if="!editor.disabled" danger block @click="handleRemove">
      删除节点
    </Button>

    <SelectModal @finish="handleUserSelect" />
  </div>
</template>
