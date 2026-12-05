<script setup lang="ts">
import type {
  StartFormFieldPermission,
  StartFormNode,
} from '@/services/start-form-schema';
import type { WorkflowOnlineStartResult } from '@mud/workflow/core';

import {
  computed,
  onBeforeUnmount,
  onMounted,
  reactive,
  ref,
  watch,
} from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Button, Field, showToast } from '@/adapters/mobile-ui';
import MudActionBar from '@/components/MudActionBar.vue';
import MudCard from '@/components/MudCard.vue';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { clearStartFormOptionCache } from '@/services/start-form-options';
import {
  applyStartFormFormulas,
  buildStartFormNodes,
  collectUnsupportedFields,
  createStartFormData,
  parseFieldPermissions,
  parseStartFormRule,
  validateStartForm,
} from '@/services/start-form-schema';
import { errorMessage } from '@/utils/errors';
import { useAppEventBus, useMobileApi, useNetwork } from '@/utils/inject';
import StartFormNodes from '@/views/start/components/StartFormNodes.vue';
import {
  buildStartPayload,
  buildSubmitFormData,
  collectUnsupportedRequiredFields,
  createStartAttemptId,
  createStartIdempotencyKey,
  firstFormError,
  isBusinessFormRejection,
  resolveExpectedRevision,
  startFailureMessage,
} from '@/views/start/start-form-logic';

/** 公式重算防抖：用户连续输入时不逐字符求值。 */
const FORMULA_DEBOUNCE = 120;

const route = useRoute();
const router = useRouter();
const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();

const definitionId = computed(() =>
  String(route.params.definitionId ?? '').trim(),
);
const flowName = computed(() => String(route.query.flowName ?? '').trim());

const loading = ref(true);
const loadError = ref('');
const businessHint = ref('');
const nodes = ref<StartFormNode[]>([]);
const rule = ref<unknown[]>([]);
const permissions = ref<
  Record<string, StartFormFieldPermission | string> | undefined
>();
const revision = ref('');
const formName = ref('');
const title = ref('');
const unsupported = ref<string[]>([]);
const formData = reactive<Record<string, unknown>>({});
const errors = ref<Record<string, string>>({});
const submitting = ref(false);
const submitError = ref('');
const success = ref<null | WorkflowOnlineStartResult>(null);

let attemptId = createStartAttemptId();
let loadSequence = 0;
let formulaTimer: ReturnType<typeof setTimeout> | undefined;

const pageTitle = computed(
  () => flowName.value || formName.value || '填写表单',
);
const ready = computed(
  () => !loading.value && !loadError.value && !businessHint.value,
);

function resetFormData(built: StartFormNode[]) {
  for (const key of Object.keys(formData))
    Reflect.deleteProperty(formData, key);
  Object.assign(formData, createStartFormData(built));
  errors.value = {};
  submitError.value = '';
}

function applyFormulas() {
  if (rule.value.length === 0) return;
  const { changed, values } = applyStartFormFormulas(rule.value, formData);
  if (!changed) return;
  for (const [key, value] of Object.entries(values)) {
    if (JSON.stringify(formData[key]) === JSON.stringify(value)) continue;
    formData[key] = value;
  }
}

watch(
  formData,
  () => {
    if (formulaTimer) clearTimeout(formulaTimer);
    formulaTimer = setTimeout(applyFormulas, FORMULA_DEBOUNCE);
  },
  { deep: true },
);

async function load() {
  const sequence = ++loadSequence;
  loading.value = true;
  loadError.value = '';
  businessHint.value = '';
  success.value = null;

  if (!definitionId.value) {
    loading.value = false;
    loadError.value = '缺少流程定义标识，请返回发起列表重新选择。';
    return;
  }
  if (!network.online) {
    loading.value = false;
    loadError.value = '网络已断开，请恢复连接后重试。';
    return;
  }

  try {
    const form = await api.startableForm(definitionId.value);
    if (sequence !== loadSequence) return;
    if (Number(form.formType) !== 0) {
      businessHint.value = '该流程使用业务表单，请在电脑端发起。';
      return;
    }
    const schema = parseStartFormRule(form.formContent);
    const parsedPermissions = parseFieldPermissions(
      form.startContext?.fieldPermissions,
    );
    const built = buildStartFormNodes(schema, parsedPermissions);
    rule.value = schema.rule;
    permissions.value = parsedPermissions;
    nodes.value = built;
    unsupported.value = collectUnsupportedFields(built);
    revision.value = resolveExpectedRevision(form);
    formName.value = form.formName ?? '';
    title.value = flowName.value || form.formName || '';
    resetFormData(built);
    attemptId = createStartAttemptId();
  } catch (reason) {
    if (sequence !== loadSequence) return;
    if (isBusinessFormRejection(reason)) {
      businessHint.value = '该流程使用业务表单，请在电脑端发起。';
      return;
    }
    loadError.value = errorMessage(reason, network.online);
  } finally {
    if (sequence === loadSequence) loading.value = false;
  }
}

async function submit() {
  if (submitting.value || success.value || !ready.value) return;
  submitError.value = '';
  const validation = validateStartForm(nodes.value, formData);
  errors.value = validation;
  const firstError = firstFormError(validation);
  if (firstError) {
    submitError.value = `请完善表单：${firstError}`;
    return;
  }
  const blocking = collectUnsupportedRequiredFields(nodes.value, formData);
  if (blocking.length > 0) {
    submitError.value = `表单包含移动端无法填写的必填字段：${blocking.join('、')}，请在电脑端发起。`;
    return;
  }
  if (!revision.value) {
    submitError.value = '流程信息已过期，请返回发起列表重新打开后再发起。';
    return;
  }
  if (!network.online) {
    submitError.value = '网络已断开，已填写内容已保留，恢复连接后可重试。';
    return;
  }

  submitting.value = true;
  try {
    const payload = buildStartPayload({
      businessTitle: title.value,
      definitionId: definitionId.value,
      expectedRevision: revision.value,
      formData: buildSubmitFormData({
        data: formData,
        permissions: permissions.value,
        rule: rule.value,
      }),
    });
    const result = await api.startOnlineForm(payload, {
      idempotencyKey: createStartIdempotencyKey(definitionId.value, attemptId),
    });
    success.value = result;
    // 成功后换新意图：再次发起同一流程不能复用上一单的幂等键。
    attemptId = createStartAttemptId();
    showToast('发起成功');
  } catch (reason) {
    submitError.value = startFailureMessage(reason);
  } finally {
    submitting.value = false;
  }
}

function goStart() {
  void router.push({ name: 'start' });
}

function goTasks() {
  void router.push({ name: 'tasks', params: { kind: 'wait' } });
}

const removeNetwork = events.on('network:change', (online) => {
  if (online && loadError.value) void load();
});
const removeSession = events.on('session:changed', (authenticated) => {
  if (!authenticated) clearStartFormOptionCache();
});

onMounted(() => void load());
onBeforeUnmount(() => {
  loadSequence += 1;
  if (formulaTimer) clearTimeout(formulaTimer);
  removeNetwork();
  removeSession();
  // 选项缓存按表单维度有效：离开页面即清，避免跨流程复用旧选项。
  clearStartFormOptionCache();
});
</script>

<template>
  <MudPage back :title="pageTitle">
    <MudSkeleton
      v-if="loading"
      class="start-form__state"
      :rows="5"
      variant="detail"
    />

    <MudErrorState
      v-else-if="loadError"
      :message="loadError"
      :offline="!network.online"
      @retry="load()"
    />

    <MudEmptyState
      v-else-if="businessHint"
      :description="businessHint"
      icon="desktop-o"
      title="需要在电脑端发起"
    >
      <template #action>
        <Button round type="primary" @click="goStart">返回发起列表</Button>
      </template>
    </MudEmptyState>

    <div v-else-if="success" class="start-form">
      <MudCard subtitle="流程已提交，可在待办中查看后续节点" title="发起成功">
        <p class="start-form__instance">实例编号：{{ success.instanceId }}</p>
      </MudCard>
    </div>

    <div v-else class="start-form">
      <MudCard
        v-if="unsupported.length"
        class="start-form__unsupported"
        title="部分字段无法在移动端填写"
      >
        <ul class="start-form__unsupported-list">
          <li v-for="item in unsupported" :key="item">{{ item }}</li>
        </ul>
        <p class="start-form__unsupported-tip">
          这些字段不会随表单提交，请在电脑端填写后发起。
        </p>
      </MudCard>

      <MudCard title="流程标题">
        <Field
          v-model="title"
          :disabled="submitting"
          label="标题"
          maxlength="100"
          placeholder="请输入流程标题"
        />
      </MudCard>

      <MudCard :title="formName || '表单内容'">
        <StartFormNodes
          base-path=""
          :disabled="submitting"
          :errors="errors"
          :nodes="nodes"
          :scope="formData"
        />
      </MudCard>

      <p v-if="submitError" class="start-form__error" role="alert">
        {{ submitError }}
      </p>
    </div>

    <template #footer>
      <MudActionBar v-if="success">
        <Button plain @click="goStart">返回发起列表</Button>
        <Button type="primary" @click="goTasks">查看待办</Button>
      </MudActionBar>
      <MudActionBar v-else-if="ready" hint="提交后可在待办中查看进展">
        <Button :disabled="submitting" plain @click="goStart">取消</Button>
        <Button :loading="submitting" type="primary" @click="submit">
          提交发起
        </Button>
      </MudActionBar>
    </template>
  </MudPage>
</template>

<style scoped>
.start-form {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter) var(--mud-space-6);
}

.start-form__state {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.start-form__instance {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
}

.start-form__unsupported-list {
  padding-left: var(--mud-space-4);
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-relaxed);
  color: var(--mud-color-warning-text);
}

.start-form__unsupported-tip {
  margin: var(--mud-space-2) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.start-form__error {
  padding: var(--mud-space-3);
  margin: 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
  border-radius: var(--mud-radius-md);
}
</style>
