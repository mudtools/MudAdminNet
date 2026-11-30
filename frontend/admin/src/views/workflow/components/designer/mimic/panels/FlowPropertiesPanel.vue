<script setup lang="ts">
import type { TreeVo } from '@/api/workflow/designer/model';
import type { FlowFormVersionVo } from '@/api/workflow/form/model';

import { computed, ref, watch } from 'vue';

import { flowFormVersions } from '@/api/workflow/form';
import { firstFieldError, START_ICON_KEYS } from '@mud/workflow/core';
import {
  AutoComplete,
  Input,
  RadioGroup,
  Select,
  Tag,
  TextArea,
  TreeSelect,
} from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';

defineOptions({ name: 'FlowPropertiesPanel' });

withDefaults(
  defineProps<{
    categoryList?: TreeVo[];
    formPathList?: TreeVo[];
  }>(),
  {
    categoryList: () => [],
    formPathList: () => [],
  },
);

const editor = useFlowEditor();
const document = editor.document;
const issues = editor.issues;

const flowName = computed({
  get: () => document.value.flowName,
  set: (value: string) =>
    editor.commit(
      (draft) => {
        draft.flowName = value;
      },
      { historyKey: 'flow.flowName' },
    ),
});

const flowCode = computed({
  get: () => document.value.flowCode,
  set: (value: string) =>
    editor.commit(
      (draft) => {
        draft.flowCode = value;
      },
      { historyKey: 'flow.flowCode' },
    ),
});

const category = computed({
  get: () => document.value.category,
  set: (value: string) =>
    editor.commit((draft) => {
      draft.category = value;
    }),
});

const icon = computed({
  get: () => document.value.icon,
  set: (value: string | undefined) =>
    editor.commit((draft) => {
      draft.icon = value?.trim() || undefined;
    }),
});

const color = computed({
  get: () => document.value.color,
  set: (value: string) =>
    editor.commit((draft) => {
      draft.color = value.trim() || undefined;
    }),
});

const description = computed({
  get: () => document.value.description,
  set: (value: string) =>
    editor.commit((draft) => {
      draft.description = value.trim() || undefined;
    }),
});

const iconOptions = [
  { label: '通用', value: 'general' },
  { label: '日程', value: 'calendar' },
  { label: '请假', value: 'leave' },
  { label: '出差', value: 'travel' },
  { label: '加班', value: 'overtime' },
  { label: '报销', value: 'expense' },
  { label: '采购', value: 'purchase' },
  { label: '用章', value: 'seal' },
  { label: '合同', value: 'contract' },
].filter((option) =>
  (START_ICON_KEYS as readonly string[]).includes(option.value),
);

const colorError = computed(() =>
  color.value && !/^#[0-9a-f]{6}$/i.test(color.value)
    ? '主题色必须为 #RRGGBB'
    : '',
);

type FormMode = 'business' | 'none' | 'online';

const formMode = computed<FormMode>(() => {
  const binding = document.value.formBinding;
  if (binding?.kind === 'ONLINE') return 'online';
  if (binding?.kind === 'BUSINESS') return 'business';
  return 'none';
});
const onlineFormId = computed(() =>
  document.value.formBinding?.kind === 'ONLINE'
    ? document.value.formBinding.formId
    : '',
);
const formVersionId = computed({
  get: () =>
    document.value.formBinding?.kind === 'ONLINE'
      ? document.value.formBinding.formVersionId
      : '',
  set: (value: string) => {
    editor.commit(
      (draft) => {
        if (draft.formBinding?.kind !== 'ONLINE') return;
        draft.formBinding = {
          kind: 'ONLINE',
          formId: draft.formBinding.formId,
          formVersionId: value.trim(),
        };
        draft.formDesign = undefined;
      },
      { historyKey: 'flow.formVersionId' },
    );
  },
});
const businessRoute = computed({
  get: () =>
    document.value.formBinding?.kind === 'BUSINESS'
      ? document.value.formBinding.route
      : '',
  set: (value: string) => {
    editor.commit(
      (draft) => {
        draft.formBinding = { kind: 'BUSINESS', route: value.trim() };
        draft.formDesign = undefined;
      },
      { historyKey: 'flow.formBinding.route' },
    );
  },
});
const formVersions = ref<FlowFormVersionVo[]>([]);
const formVersionOptions = computed(() =>
  formVersions.value.map((item) => {
    const status =
      item.isPublish === 1
        ? '已发布'
        : item.isPublish === 9
          ? '已失效'
          : '工作版本';
    return {
      label: `${item.version || item.id} · ${status}`,
      value: item.id,
    };
  }),
);
let formVersionRequestSeq = 0;

function setFormMode(mode: FormMode) {
  editor.commit(
    (draft) => {
      if (mode === 'online') {
        const current = draft.formBinding;
        draft.formBinding = {
          kind: 'ONLINE',
          formId: current?.kind === 'ONLINE' ? current.formId : '',
          formVersionId:
            current?.kind === 'ONLINE' ? current.formVersionId : '',
        };
      } else if (mode === 'business') {
        const current = draft.formBinding;
        draft.formBinding = {
          kind: 'BUSINESS',
          route: current?.kind === 'BUSINESS' ? current.route : '',
        };
      } else {
        draft.formBinding = null;
      }
      draft.formDesign = undefined;
    },
    { historyKey: 'flow.formBinding' },
  );
}

function changeFormMode(value: unknown) {
  if (value === 'online' || value === 'business' || value === 'none') {
    setFormMode(value);
  }
}

function selectOnlineForm(value: unknown) {
  const formId = String(value ?? '');
  editor.commit(
    (draft) => {
      const current = draft.formBinding;
      const formVersionId =
        current?.kind === 'ONLINE' && current.formId === formId
          ? current.formVersionId
          : draft.formDesign?.formId === formId
            ? draft.formDesign.formVersionId
            : '';
      draft.formBinding = { kind: 'ONLINE', formId, formVersionId };
      draft.formDesign = undefined;
    },
    { historyKey: 'flow.formBinding.formId' },
  );
}

watch(
  onlineFormId,
  async (formId) => {
    const requestSeq = ++formVersionRequestSeq;
    formVersions.value = [];
    if (!formId) return;
    try {
      const versions = await flowFormVersions(formId);
      if (requestSeq !== formVersionRequestSeq) return;
      formVersions.value = versions;
      const binding = document.value.formBinding;
      if (
        binding?.kind !== 'ONLINE' ||
        binding.formId !== formId ||
        binding.formVersionId
      ) {
        return;
      }
      const preferred =
        versions.find((item) => item.isPublish === 0) ??
        versions.find((item) => item.isPublish === 1) ??
        versions[0];
      if (preferred?.id) formVersionId.value = preferred.id;
    } catch {
      if (requestSeq === formVersionRequestSeq) formVersions.value = [];
    }
  },
  { immediate: true },
);

const statusText = computed(() => {
  const status = document.value.definitionStatus;
  if (status === 'published') return '已发布';
  if (status === 'invalid') return '已失效';
  if (status === 'draft') return '草稿';
  if (document.value.isPublish === 1) return '已发布';
  if (document.value.isPublish === 9) return '已失效';
  return '未发布';
});

const nameError = computed(() =>
  firstFieldError(issues.value, undefined, 'flowName'),
);
const codeError = computed(() =>
  firstFieldError(issues.value, undefined, 'flowCode'),
);

const categoryFieldNames = {
  children: 'children',
  label: 'name',
  value: 'id',
};
const formBindingError = computed(() =>
  firstFieldError(issues.value, undefined, 'formBinding'),
);
</script>

<template>
  <div class="flex flex-col gap-4">
    <div class="flex items-center justify-between">
      <h3 class="text-sm font-semibold">流程属性</h3>
      <Tag
        :color="
          document.definitionStatus === 'published'
            ? 'green'
            : document.definitionStatus === 'invalid'
              ? 'red'
              : 'default'
        "
      >
        {{ statusText }}
      </Tag>
    </div>

    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">流程名称</span>
      <Input
        v-model:value="flowName"
        :disabled="editor.disabled"
        :status="nameError ? 'error' : undefined"
        placeholder="请输入流程名称"
      />
      <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">流程编码</span>
      <Input
        v-model:value="flowCode"
        :disabled="editor.disabled"
        :status="codeError ? 'error' : undefined"
        placeholder="请输入流程编码"
      />
      <span v-if="codeError" class="text-xs text-red-500">{{ codeError }}</span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">流程分类</span>
      <TreeSelect
        v-model:value="category"
        :tree-data="categoryList"
        :field-names="categoryFieldNames"
        :disabled="editor.disabled"
        allow-clear
        placeholder="请选择流程分类"
        tree-default-expand-all
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">发起页图标</span>
      <Select
        v-model:value="icon"
        :options="iconOptions"
        :disabled="editor.disabled"
        allow-clear
        placeholder="默认按分类色块 + 通用图标"
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">发起页主题色</span>
      <Input
        v-model:value="color"
        :disabled="editor.disabled"
        :status="colorError ? 'error' : undefined"
        placeholder="#2f6bff"
      />
      <span v-if="colorError" class="text-xs text-red-500">{{
        colorError
      }}</span>
      <span v-else class="text-muted-foreground text-xs">
        留空时按分类自动取色，刷新不跳色。
      </span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">发起页说明</span>
      <TextArea
        v-model:value="description"
        :disabled="editor.disabled"
        :maxlength="500"
        :rows="2"
        placeholder="一句话说明用途，最长 500 字"
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">表单类型</span>
      <RadioGroup
        :value="formMode"
        :disabled="editor.disabled"
        :options="[
          { label: '在线表单', value: 'online' },
          { label: '业务表单', value: 'business' },
          { label: '无表单', value: 'none' },
        ]"
        @update:value="changeFormMode"
      />
    </div>
    <template v-if="formMode === 'online'">
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">在线表单</span>
        <TreeSelect
          :value="onlineFormId"
          :tree-data="formPathList"
          :field-names="categoryFieldNames"
          :disabled="editor.disabled"
          allow-clear
          show-search
          placeholder="请选择已有在线表单"
          tree-default-expand-all
          @update:value="selectOnlineForm"
        />
        <span v-if="formPathList.length === 0" class="text-xs text-red-500">
          请先在表单库发布在线表单，再返回选择
        </span>
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">表单版本</span>
        <AutoComplete
          v-model:value="formVersionId"
          :options="formVersionOptions"
          :disabled="editor.disabled || !onlineFormId"
          :filter-option="
            (input: string, option: { label?: string; value?: string }) =>
              String(option.label ?? '')
                .toLowerCase()
                .includes(input.toLowerCase()) ||
              String(option.value ?? '')
                .toLowerCase()
                .includes(input.toLowerCase())
          "
          placeholder="选择或输入精确版本 ID / 工作版本 ID"
        />
        <span class="text-muted-foreground text-xs">
          发布时固化此版本；工作版本可在保存/发布时一并处理。
        </span>
      </div>
    </template>
    <div v-else-if="formMode === 'business'" class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">业务表单路由</span>
      <Input
        v-model:value="businessRoute"
        :disabled="editor.disabled"
        :status="formBindingError ? 'error' : undefined"
        placeholder="如 system/process/approve"
      />
    </div>
    <div v-else class="text-muted-foreground text-xs">当前流程不绑定表单。</div>
    <span v-if="formBindingError" class="text-xs text-red-500">
      {{ formBindingError }}
    </span>

    <div class="text-muted-foreground flex flex-col gap-1 text-xs">
      <span>定义 ID：{{ document.id || '保存后生成' }}</span>
      <span>当前版本：{{ document.version || '-' }}</span>
      <span>设计 revision：{{ document.designRevision }}</span>
      <span>可编辑：{{ document.canEdit ? '是' : '否' }}</span>
      <span>修改即时写回，Ctrl/Cmd+S 保存；发布请使用顶栏“发布”。</span>
    </div>
  </div>
</template>
