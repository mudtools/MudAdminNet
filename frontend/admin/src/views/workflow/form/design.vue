<!-- 表单库薄壳：负责路由加载、权限、保存/发布与离开确认，编辑能力由受控组件承载 -->
<script setup lang="ts">
import type { FlowFormVo } from '@/api/workflow/form/model';
import type { FormRuleSchema } from '@mud/workflow/views/start';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';

import {
  flowFormInfo,
  flowFormPublish,
  flowFormSaveContent,
} from '@/api/workflow/form';
import { useAccess } from '@/components/access';
import { Alert, Button, message, Space, Spin, Tag } from 'antdv-next';

import {
  emptyFormRule,
  parseFormRule,
  stringifyFormRule,
  validateFormRule,
} from '@mud/workflow/views/start';

import WorkflowFormDesigner from './components/WorkflowFormDesigner.vue';

const route = useRoute();
const router = useRouter();
const { hasAccessByCodes } = useAccess();

/** 表单 id 为雪花 id，超出 Number 安全整数范围，必须保持字符串 */
const formId = String(route.query.id ?? '');
const forceReadonly = route.query.readonly === '1';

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
  () => !forceReadonly && hasAccessByCodes(['workflow:form:edit']),
);
const canPublishForm = computed(
  () => canEditForm.value && hasAccessByCodes(['workflow:form:publish']),
);
const readonly = computed(
  () =>
    !canEditForm.value ||
    ((form.value?.isPublish ?? 0) !== 0 && !form.value?.hasDraft),
);

async function load() {
  loading.value = true;
  loadError.value = '';
  try {
    const detail = await flowFormInfo(formId);
    form.value = detail;
    // 父层 Schema 是唯一真源；编辑器实例异步就绪后会回填该值。
    schema.value = parseFormRule(detail.formContent);
  } catch (error) {
    loadError.value =
      error instanceof Error ? error.message : '表单设计器加载失败';
  } finally {
    loading.value = false;
  }
}

async function save(silent = false): Promise<boolean> {
  if (!canEditForm.value) {
    message.warning('没有表单编辑权限');
    return false;
  }
  if (readonly.value) {
    message.warning('已发布/已失效的表单不可修改，请复制新版本');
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
    await flowFormSaveContent(formId, stringifyFormRule(next));
    schema.value = next;
    dirty.value = false;
    if (!silent) {
      message.success('保存成功');
    }
    return true;
  } catch (error) {
    message.error(
      error instanceof Error ? error.message : '表单保存失败，请稍后重试',
    );
    return false;
  } finally {
    saving.value = false;
  }
}

async function publish() {
  if (!canPublishForm.value) {
    message.warning('没有表单发布权限');
    return;
  }
  publishing.value = true;
  try {
    if (!(await save(true))) {
      return;
    }
    await flowFormPublish(formId);
    message.success('发布成功');
    await load();
  } catch (error) {
    message.error(
      error instanceof Error ? error.message : '表单发布失败，请稍后重试',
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
    return window.confirm('存在未保存的表单改动，确认离开？');
  }
  return true;
});

onMounted(async () => {
  window.addEventListener('beforeunload', beforeUnload);
  await load();
});
onBeforeUnmount(() => window.removeEventListener('beforeunload', beforeUnload));
</script>

<template>
  <div class="workflow-form-design">
    <div class="design-header">
      <Space>
        <Button @click="back">返回</Button>
        <span class="text-base font-medium">
          {{ form?.formName || '表单设计' }}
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
                ? '草稿待发布'
                : '已发布'
              : form?.isPublish === 9
                ? '已失效'
                : '未发布'
          }}
        </Tag>
      </Space>
      <Space>
        <template v-if="!readonly">
          <Button v-if="canEditForm" :loading="saving" @click="save()">
            保存草稿
          </Button>
          <Button
            v-if="canPublishForm"
            type="primary"
            :loading="saving || publishing"
            @click="publish"
          >
            保存并发布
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
        <Button size="small" @click="load">重试</Button>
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
