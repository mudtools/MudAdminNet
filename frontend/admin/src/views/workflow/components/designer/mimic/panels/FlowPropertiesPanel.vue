<script setup lang="ts">
import type { TreeVo } from '@/api/workflow/designer/model';
import type { FlowFormVersionVo } from '@/api/workflow/form/model';

import { computed, h, ref, watch } from 'vue';

import { flowFormVersions } from '@/api/workflow/form';
import { IconPicker } from '@mud/ui/business/icon-picker';
import { useI18n } from '@mud/ui/locales';
import {
  BUSINESS_FORM_MANIFEST,
  clearStaleBusinessDescriptor,
  findBusinessFormManifest,
  firstFieldError,
} from '@mud/workflow/core';
import {
  AutoComplete,
  Input,
  Modal,
  RadioGroup,
  Select,
  Tag,
  TextArea,
  TreeSelect,
} from 'antdv-next';

import BusinessDescriptorReconcile from '../components/BusinessDescriptorReconcile.vue';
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

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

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

const colorError = computed(() =>
  color.value && !/^#[0-9a-f]{6}$/i.test(color.value)
    ? t('pages.workflow.mimic.flowProperties.colorInvalid')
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
interface FormVersionOption {
  disabled: boolean;
  label: string;
  statusKey: 'invalid' | 'published' | 'workingDraft';
  value: string;
}
const formVersionOptions = computed<FormVersionOption[]>(() =>
  formVersions.value.map((item) => ({
    // 已失效版本不允许再被绑定。
    disabled: item.isPublish === 9,
    label: `${item.version || item.id} · ${versionStatusText(item)}`,
    statusKey:
      item.isPublish === 1
        ? 'published'
        : item.isPublish === 9
          ? 'invalid'
          : 'workingDraft',
    value: item.id,
  })),
);
function versionStatusText(item: FlowFormVersionVo): string {
  if (item.isPublish === 1) return t('pages.workflow.mimic.status.published');
  if (item.isPublish === 9) return t('pages.workflow.mimic.status.invalid');
  return t('pages.workflow.mimic.flowProperties.versionWorking');
}
function versionStatusColor(statusKey: FormVersionOption['statusKey']): string {
  if (statusKey === 'published') return 'bg-emerald-500';
  if (statusKey === 'invalid') return 'bg-red-400';
  return 'bg-blue-400';
}
/** Select 的 optionRender 只透传原始 option，这里恢复状态键并兜底。 */
function optionStatusKey(option: unknown): FormVersionOption['statusKey'] {
  const statusKey = (option as null | { statusKey?: unknown })?.statusKey;
  return statusKey === 'invalid' || statusKey === 'published'
    ? statusKey
    : 'workingDraft';
}
let formVersionRequestSeq = 0;

/** 业务路由候选来自共享清单，允许自由输入未登记 route（失焦后提示） */
const businessRouteOptions = computed(() =>
  BUSINESS_FORM_MANIFEST.map((entry) => ({ value: entry.route })),
);
const routeTouched = ref(false);
const businessRouteRegistered = computed(() => {
  const route = businessRoute.value.trim();
  return !route || Boolean(findBusinessFormManifest(route));
});
const routeHintText = computed(() =>
  routeTouched.value && !businessRouteRegistered.value
    ? t('pages.workflow.mimic.flowProperties.unregisteredRoute')
    : '',
);

const formModeOptions = computed(() => [
  {
    value: 'online',
    label: h('span', { class: 'flex flex-col' }, [
      h(
        'span',
        { class: 'text-xs font-medium' },
        t('pages.workflow.mimic.flowProperties.online'),
      ),
      h(
        'span',
        { class: 'text-[11px] text-muted-foreground' },
        t('pages.workflow.mimic.flowProperties.onlineDesc'),
      ),
    ]),
  },
  {
    value: 'business',
    label: h('span', { class: 'flex flex-col' }, [
      h(
        'span',
        { class: 'text-xs font-medium' },
        t('pages.workflow.mimic.flowProperties.business'),
      ),
      h(
        'span',
        { class: 'text-[11px] text-muted-foreground' },
        t('pages.workflow.mimic.flowProperties.businessDesc'),
      ),
    ]),
  },
  {
    value: 'none',
    label: h('span', { class: 'flex flex-col' }, [
      h(
        'span',
        { class: 'text-xs font-medium' },
        t('pages.workflow.mimic.flowProperties.none'),
      ),
      h(
        'span',
        { class: 'text-[11px] text-muted-foreground' },
        t('pages.workflow.mimic.flowProperties.noneDesc'),
      ),
    ]),
  },
]);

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
      // I2：切离业务表单即清理描述符快照，避免残留死结
      if (mode !== 'business') clearStaleBusinessDescriptor(draft);
    },
    { historyKey: 'flow.formBinding' },
  );
}

function changeFormMode(value: unknown) {
  if (value !== 'online' && value !== 'business' && value !== 'none') return;
  // 原态为 business 且已配置描述符时先告知后果，确认后再切换
  if (
    value !== 'business' &&
    formMode.value === 'business' &&
    document.value.startExt?.BusinessFormDescriptor
  ) {
    Modal.confirm({
      title: t('pages.workflow.mimic.flowProperties.switchFormModeTitle'),
      content: t('pages.workflow.mimic.flowProperties.switchFormModeContent'),
      okText: t('pages.common.confirm'),
      cancelText: t('pages.common.cancel'),
      onOk: () => setFormMode(value),
    });
    return;
  }
  setFormMode(value);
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
      // 兜底同样排除已失效版本：全失效时保持空选择，由用户从下拉里显式处理。
      const preferred =
        versions.find((item) => item.isPublish === 0) ??
        versions.find((item) => item.isPublish === 1) ??
        versions.find((item) => item.isPublish !== 9);
      if (preferred?.id) formVersionId.value = preferred.id;
    } catch {
      if (requestSeq === formVersionRequestSeq) formVersions.value = [];
    }
  },
  { immediate: true },
);

const statusText = computed(() => {
  const status = document.value.definitionStatus;
  if (status === 'published') return t('pages.workflow.mimic.status.published');
  if (status === 'invalid') return t('pages.workflow.mimic.status.invalid');
  if (status === 'draft') return t('pages.workflow.mimic.status.draft');
  if (document.value.isPublish === 1)
    return t('pages.workflow.mimic.status.published');
  if (document.value.isPublish === 9)
    return t('pages.workflow.mimic.status.invalid');
  return t('pages.workflow.mimic.status.unpublished');
});

const nameError = computed(() =>
  firstFieldError(issues.value, undefined, 'flowName'),
);
const codeError = computed(() =>
  firstFieldError(issues.value, undefined, 'flowCode'),
);
/** 已有定义：流程编码是版本族身份，设计器内只读（后端同样拒绝改写） */
const isExistingFlow = computed(() => Boolean(document.value.id));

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
      <h3 class="text-sm font-semibold">
        {{ $t('pages.workflow.mimic.flowProperties.title') }}
      </h3>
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
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.flowName')
      }}</span>
      <Input
        v-model:value="flowName"
        :disabled="editor.disabled"
        :status="nameError ? 'error' : undefined"
        :placeholder="
          $t('pages.workflow.mimic.flowProperties.flowNamePlaceholder')
        "
      />
      <span v-if="nameError" class="text-xs text-red-500">{{ nameError }}</span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.flowCode')
      }}</span>
      <Input
        v-model:value="flowCode"
        :disabled="editor.disabled || isExistingFlow"
        :status="codeError ? 'error' : undefined"
        :placeholder="
          $t('pages.workflow.mimic.flowProperties.flowCodePlaceholder')
        "
      />
      <span v-if="codeError" class="text-xs text-red-500">{{ codeError }}</span>
      <span v-if="isExistingFlow" class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.processDefinition.flowCodeImmutable') }}
      </span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.category')
      }}</span>
      <TreeSelect
        v-model:value="category"
        :tree-data="categoryList"
        :field-names="categoryFieldNames"
        :disabled="editor.disabled"
        allow-clear
        :placeholder="
          $t('pages.workflow.mimic.flowProperties.categoryPlaceholder')
        "
        tree-default-expand-all
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.icon')
      }}</span>
      <IconPicker
        v-model="icon"
        :disabled="editor.disabled"
        :placeholder="$t('pages.workflow.mimic.flowProperties.iconPlaceholder')"
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.color')
      }}</span>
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
        {{ $t('pages.workflow.mimic.flowProperties.colorHint') }}
      </span>
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.description')
      }}</span>
      <TextArea
        v-model:value="description"
        :disabled="editor.disabled"
        :maxlength="500"
        :rows="2"
        :placeholder="
          $t('pages.workflow.mimic.flowProperties.descriptionPlaceholder')
        "
      />
    </div>
    <div class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.formType')
      }}</span>
      <RadioGroup
        :value="formMode"
        :disabled="editor.disabled"
        :options="formModeOptions"
        @update:value="changeFormMode"
      />
    </div>
    <template v-if="formMode === 'online'">
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">{{
          $t('pages.workflow.mimic.flowProperties.onlineForm')
        }}</span>
        <TreeSelect
          :value="onlineFormId"
          :tree-data="formPathList"
          :field-names="categoryFieldNames"
          :disabled="editor.disabled"
          allow-clear
          show-search
          :placeholder="
            $t('pages.workflow.mimic.flowProperties.onlineFormPlaceholder')
          "
          tree-default-expand-all
          @update:value="selectOnlineForm"
        />
        <span v-if="formPathList.length === 0" class="text-xs text-red-500">
          {{ $t('pages.workflow.mimic.flowProperties.noOnlineForm') }}
        </span>
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">{{
          $t('pages.workflow.mimic.flowProperties.formVersion')
        }}</span>
        <Select
          v-model:value="formVersionId"
          :options="formVersionOptions"
          :disabled="editor.disabled || !onlineFormId"
          :placeholder="
            $t('pages.workflow.mimic.flowProperties.formVersionPlaceholder')
          "
          option-filter-prop="label"
          option-label-prop="label"
          show-search
        >
          <template #optionRender="{ option }">
            <span class="flex items-center gap-2">
              <span
                class="h-1.5 w-1.5 shrink-0 rounded-full"
                :class="versionStatusColor(optionStatusKey(option))"
              />
              <span class="truncate">{{ option.label }}</span>
            </span>
          </template>
        </Select>
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.mimic.flowProperties.formVersionHint') }}
        </span>
      </div>
    </template>
    <div v-else-if="formMode === 'business'" class="flex flex-col gap-1">
      <span class="text-muted-foreground text-xs">{{
        $t('pages.workflow.mimic.flowProperties.businessRoute')
      }}</span>
      <AutoComplete
        v-model:value="businessRoute"
        :options="businessRouteOptions"
        :disabled="editor.disabled"
        :status="routeHintText ? 'warning' : undefined"
        :filter-option="
          (input: string, option: { value?: string }) =>
            String(option.value ?? '')
              .toLowerCase()
              .includes(input.toLowerCase())
        "
        :placeholder="
          $t('pages.workflow.mimic.flowProperties.businessRoutePlaceholder')
        "
        @blur="routeTouched = true"
      />
      <span v-if="routeHintText" class="text-xs text-amber-500">
        {{ routeHintText }}
      </span>
      <BusinessDescriptorReconcile :document="document" />
    </div>
    <div v-else class="text-muted-foreground text-xs">
      {{ $t('pages.workflow.mimic.flowProperties.noForm') }}
    </div>
    <span v-if="formBindingError" class="text-xs text-red-500">
      {{ formBindingError }}
    </span>

    <div class="text-muted-foreground flex flex-col gap-1 text-xs">
      <span>
        {{
          $t('pages.workflow.mimic.flowProperties.definitionId', {
            value:
              document.id ||
              $t('pages.workflow.mimic.releasePanel.generatedAfterSave'),
          })
        }}
      </span>
      <span>
        {{
          $t('pages.workflow.mimic.flowProperties.currentVersion', {
            value: document.version || '-',
          })
        }}
      </span>
      <span>
        {{
          $t('pages.workflow.mimic.flowProperties.revision', {
            value: document.designRevision,
          })
        }}
      </span>
      <span>
        {{
          $t('pages.workflow.mimic.flowProperties.editable', {
            value: document.canEdit
              ? $t('pages.workflow.mimic.flowProperties.yes')
              : $t('pages.workflow.mimic.flowProperties.no'),
          })
        }}
      </span>
      <span>{{ $t('pages.workflow.mimic.flowProperties.footer') }}</span>
    </div>
  </div>
</template>
