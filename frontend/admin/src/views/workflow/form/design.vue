<!-- 表单库薄壳：负责路由加载、权限、保存/发布与离开确认，编辑能力由受控组件承载 -->
<script setup lang="ts">
import type { FlowFormVo } from '@/api/workflow/form/model';
import type { FormRuleSchema } from '@mud/workflow/core';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';

import {
  flowFormInfo,
  flowFormPublish,
  flowFormSaveContent,
} from '@/api/workflow/form';
import { useAccess } from '@/components/access';
import { useI18n } from '@mud/ui/locales';
import {
  emptyFormRule,
  parseFormRule,
  stringifyFormRule,
  validateFormRule,
} from '@mud/workflow/core';
import { Alert, Button, message, Space, Spin, Tag } from 'antdv-next';

import WorkflowFormDesigner from './components/WorkflowFormDesigner.vue';

const route = useRoute();
const router = useRouter();
const { hasAccessByCodes } = useAccess();
const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/** 表单 id 为雪花 id，超出 Number 安全整数范围，必须保持字符串 */
const formId = computed(() => String(route.query.id ?? ''));
const forceReadonly = computed(() => route.query.readonly === '1');

const loading = ref(true);
const loadError = ref('');
const saving = ref(false);
const publishing = ref(false);
const form = ref<FlowFormVo>();
const schema = ref<FormRuleSchema>(emptyFormRule());
const formDesigner = ref<{
  getSchema: () => FormRuleSchema;
  validate: () => string[];
}>();
const dirty = ref(false);

const canEditForm = computed(
  () => !forceReadonly.value && hasAccessByCodes(['workflow:form:edit']),
);
const canPublishForm = computed(
  () => canEditForm.value && hasAccessByCodes(['workflow:form:publish']),
);
const readonly = computed(
  () =>
    !canEditForm.value ||
    ((form.value?.isPublish ?? 0) !== 0 && !form.value?.hasDraft),
);

let loadSeq = 0;

async function load() {
  const current = ++loadSeq;
  const id = formId.value;
  loading.value = true;
  loadError.value = '';
  try {
    const detail = await flowFormInfo(id);
    if (current !== loadSeq) return;
    form.value = detail;
    // 父层 Schema 是唯一真源；编辑器实例异步就绪后会回填该值。
    schema.value = parseFormRule(detail.formContent);
  } catch (error) {
    if (current === loadSeq) {
      loadError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.form.designerLoadFailed');
    }
  } finally {
    if (current === loadSeq) loading.value = false;
  }
}

async function save(silent = false): Promise<boolean> {
  if (saving.value) return false;
  if (!canEditForm.value) {
    message.warning(t('pages.workflow.form.noEditPermission'));
    return false;
  }
  if (readonly.value) {
    message.warning(t('pages.workflow.form.readOnlyHint'));
    return false;
  }
  const next = formDesigner.value?.getSchema() ?? schema.value;
  const errors = formDesigner.value?.validate() ?? validateFormRule(next);
  if (errors.length > 0) {
    message.error(errors[0]);
    return false;
  }
  saving.value = true;
  try {
    await flowFormSaveContent(formId.value, stringifyFormRule(next));
    schema.value = next;
    dirty.value = false;
    if (!silent) {
      message.success(t('pages.workflow.form.saveSuccess'));
    }
    return true;
  } catch (error) {
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.form.saveFailed'),
    );
    return false;
  } finally {
    saving.value = false;
  }
}

async function publish() {
  if (!canPublishForm.value) {
    message.warning(t('pages.workflow.form.noPublishPermission'));
    return;
  }
  publishing.value = true;
  try {
    if (!(await save(true))) {
      return;
    }
    await flowFormPublish(formId.value);
    message.success(t('pages.workflow.form.publishSuccess'));
    await load();
  } catch (error) {
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.form.publishFailed'),
    );
  } finally {
    publishing.value = false;
  }
}

function back() {
  router.push('/workflow/formCenter/library');
}

function beforeUnload(event: BeforeUnloadEvent) {
  if (dirty.value) {
    event.preventDefault();
  }
}

onBeforeRouteLeave(() => {
  if (dirty.value) {
    return window.confirm(t('pages.workflow.form.unsavedLeaveConfirm'));
  }
  return true;
});

watch(formId, (next, prev) => {
  if (!next || next === prev) return;
  dirty.value = false;
  void load();
});

onMounted(async () => {
  window.addEventListener('beforeunload', beforeUnload);
  await load();
});
onBeforeUnmount(() => {
  loadSeq++;
  window.removeEventListener('beforeunload', beforeUnload);
});
</script>

<template>
  <div class="workflow-form-design">
    <div class="design-header">
      <Space>
        <Button @click="back">{{ $t('pages.workflow.form.back') }}</Button>
        <span class="text-base font-medium">
          {{ form?.formName || $t('pages.workflow.form.designTitle') }}
        </span>
        <Tag>{{ form?.formCode }}</Tag>
        <Tag>{{ form?.version }}</Tag>
        <Tag
          :color="
            form?.isPublish === 1
              ? form?.hasDraft
                ? 'warning'
                : 'success'
              : form?.isPublish === 9
                ? 'error'
                : 'default'
          "
        >
          {{
            form?.isPublish === 1
              ? form?.hasDraft
                ? $t('pages.workflow.form.draftPendingPublish')
                : $t('pages.workflow.form.publishPublished')
              : form?.isPublish === 9
                ? $t('pages.workflow.form.publishInvalid')
                : $t('pages.workflow.form.publishUnpublished')
          }}
        </Tag>
      </Space>
      <Space>
        <template v-if="!readonly">
          <Button v-if="canEditForm" :loading="saving" @click="save()">
            {{ $t('pages.workflow.form.saveDraft') }}
          </Button>
          <Button
            v-if="canPublishForm"
            type="primary"
            :loading="saving || publishing"
            @click="publish"
          >
            {{ $t('pages.workflow.form.saveAndPublish') }}
          </Button>
        </template>
      </Space>
    </div>

    <Alert
      v-if="loadError"
      type="error"
      show-icon
      :message="loadError"
      class="m-4"
    >
      <template #action>
        <Button size="small" @click="load">
          {{ $t('pages.workflow.form.retry') }}
        </Button>
      </template>
    </Alert>
    <div v-if="loading" class="flex h-[70vh] items-center justify-center">
      <Spin />
    </div>
    <div v-else-if="!loadError" class="design-body">
      <WorkflowFormDesigner
        ref="formDesigner"
        v-model="schema"
        :readonly="readonly"
        :disabled="saving || publishing"
        @update:model-value="dirty = true"
      />
    </div>
  </div>
</template>

<style scoped>
.workflow-form-design {
  display: flex;
  flex-direction: column;
  height: calc(100vh - 100px);
  padding: 12px;
}

.design-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-bottom: 12px;
}

.design-body {
  flex: 1;
  min-height: 0;
  overflow: hidden;
}
</style>
