<!-- 在线表单设计器：FcDesigner 拖拽 + JSON 高级模式；保存前走统一 rule 校验 -->
<script setup lang="ts">
import type { FlowFormVo } from '@/api/workflow/form/model';

import type { FormRuleSchema } from './components/rule-schema';

import {
  computed,
  defineAsyncComponent,
  onBeforeUnmount,
  onMounted,
  ref,
} from 'vue';
import { onBeforeRouteLeave, useRoute, useRouter } from 'vue-router';

import {
  flowFormInfo,
  flowFormPublish,
  flowFormSaveContent,
} from '@/api/workflow/form';
import { useAccess } from '@/components/access';
import { Button, message, Modal, Space, Spin, Tag } from 'antdv-next';
import JsonEditorVue from 'json-editor-vue';

import {
  emptyFormRule,
  parseFormRule,
  stringifyFormRule,
  validateFormRule,
} from './components/rule-schema';

import 'form-create-antd-designer-next/src/style/index.css';

const jsonEditorMode: any = 'text';

const FcDesigner = defineAsyncComponent(
  () => import('form-create-antd-designer-next'),
);

const route = useRoute();
const router = useRouter();
const { hasAccessByCodes } = useAccess();

const formId = Number(route.query.id ?? 0);
const forceReadonly = route.query.readonly === '1';

const loading = ref(true);
const saving = ref(false);
const form = ref<FlowFormVo>();
const schema = ref<FormRuleSchema>(emptyFormRule());
const designerRef = ref<any>();
const dirty = ref(false);

const readonly = computed(
  () => forceReadonly || (form.value?.isPublish ?? 0) !== 0,
);

async function load() {
  loading.value = true;
  try {
    const detail = await flowFormInfo(formId);
    form.value = detail;
    schema.value = parseFormRule(detail.formContent);
    await Promise.resolve();
    applyToDesigner(schema.value);
  } finally {
    loading.value = false;
  }
}

function applyToDesigner(value: FormRuleSchema) {
  const designer = designerRef.value;
  if (!designer) {
    return;
  }
  designer.setRule?.(value.rule ?? []);
  designer.setOption?.(value.option ?? {});
  designer.disabled?.(readonly.value);
}

/** 取设计器当前内容并包装（设计器未就绪时回退已有 schema） */
function currentSchema(): FormRuleSchema {
  const designer = designerRef.value;
  return {
    ...schema.value,
    rule: designer?.getRule?.() ?? schema.value.rule,
    option: designer?.getOption?.() ?? schema.value.option,
  };
}

async function save(silent = false): Promise<boolean> {
  if (readonly.value) {
    message.warning('已发布/已失效的表单不可修改，请复制新版本');
    return false;
  }
  const next = currentSchema();
  const errors = validateFormRule(next);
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
  } finally {
    saving.value = false;
  }
}

async function publish() {
  if (!(await save(true))) {
    return;
  }
  await flowFormPublish(formId);
  message.success('发布成功');
  await load();
}

/* ---------------- JSON 高级模式 ---------------- */
const jsonOpen = ref(false);
const jsonText = ref('');

function openJson() {
  jsonText.value = JSON.stringify(currentSchema(), null, 2);
  jsonOpen.value = true;
}

function applyJson() {
  let parsed: FormRuleSchema;
  try {
    parsed = JSON.parse(jsonText.value);
  } catch {
    message.error('JSON 格式非法');
    return;
  }
  const errors = validateFormRule(parsed);
  if (errors.length > 0) {
    message.error(errors[0]);
    return;
  }
  schema.value = parsed;
  applyToDesigner(parsed);
  dirty.value = true;
  jsonOpen.value = false;
  message.success('已应用到设计器，保存后生效');
}

function back() {
  router.push('/workflow/form');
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
              ? 'success'
              : form?.isPublish === 9
                ? 'error'
                : 'default'
          "
        >
          {{
            form?.isPublish === 1
              ? '已发布'
              : form?.isPublish === 9
                ? '已失效'
                : '未发布'
          }}
        </Tag>
      </Space>
      <Space>
        <Button @click="openJson">JSON 模式</Button>
        <template v-if="!readonly">
          <Button :loading="saving" @click="save()">保存草稿</Button>
          <Button
            v-if="hasAccessByCodes(['workflow:form:publish'])"
            type="primary"
            :loading="saving"
            @click="publish"
          >
            保存并发布
          </Button>
        </template>
      </Space>
    </div>

    <div v-if="loading" class="flex h-[70vh] items-center justify-center">
      <Spin />
    </div>
    <div v-else class="design-body">
      <FcDesigner
        ref="designerRef"
        height="100%"
        :disabled="readonly"
        @change="dirty = true"
      />
    </div>

    <Modal
      v-model:open="jsonOpen"
      title="表单规则 JSON"
      width="820px"
      ok-text="应用到设计器"
      @ok="applyJson"
    >
      <div class="h-[520px] w-full">
        <JsonEditorVue
          v-model="jsonText"
          class="h-full"
          :mode="jsonEditorMode"
          :main-menu-bar="false"
          :status-bar="false"
        />
      </div>
    </Modal>
  </div>
</template>

<style scoped>
.workflow-form-design {
  display: flex;
  height: calc(100vh - 100px);
  flex-direction: column;
  padding: 12px;
}

.design-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-bottom: 12px;
}

.design-body {
  min-height: 0;
  flex: 1;
  overflow: hidden;
  border: 1px solid var(--ant-color-border);
  border-radius: 8px;
}
</style>
