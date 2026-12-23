<script setup lang="ts">
import type {
  StartFormFieldPermission,
  StartFormNode,
} from '@/services/start-form';
import type { WorkflowOnlineStartResult } from '@mud/workflow/core';

import {
  computed,
  nextTick,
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
import { $t as t } from '@/locales';
import {
  applyStartFormFormulas,
  buildStartFormNodes,
  collectUnsupportedFields,
  createStartFormData,
  parseFieldPermissions,
  parseStartFormRule,
  validateStartForm,
} from '@/services/start-form';
import { clearStartFormOptionCache } from '@/services/start-form-options';
import { errorMessage } from '@/utils/errors';
import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useRuntime,
} from '@/utils/inject';
import StartFormNodes from '@/views/start/components/StartFormNodes.vue';
import {
  isStartFormDraftStale,
  readStartFormDraft,
  removeStartFormDraft,
  startFormDraftKey,
  writeStartFormDraft,
} from '@/views/start/start-form-draft';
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
/** 草稿防抖：连续输入只在停顿后写入本地存储。 */
const DRAFT_SAVE_DEBOUNCE = 300;

const route = useRoute();
const router = useRouter();
const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();
const runtime = useRuntime();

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
const formId = ref('');
const formVersionId = ref('');
const title = ref('');
const restoredFromDraft = ref(false);
const draftStale = ref(false);
// 联动会改变可见性，因此不支持字段提示随表单值实时重算。
const unsupported = computed(() =>
  collectUnsupportedFields(nodes.value, formData),
);
const formData = reactive<Record<string, unknown>>({});
const errors = ref<Record<string, string>>({});
const submitting = ref(false);
const submitError = ref('');
const success = ref<null | WorkflowOnlineStartResult>(null);

let attemptId = createStartAttemptId();
let loadSequence = 0;
let submitFailed = false;
let lastIntent = '';
let formulaTimer: ReturnType<typeof setTimeout> | undefined;
let draftTimer: ReturnType<typeof setTimeout> | undefined;
let draftSaveSuppressed = false;

const pageTitle = computed(
  () =>
    flowName.value || formName.value || t('pages.app.start.form.defaultTitle'),
);
const ready = computed(
  () => !loading.value && !loadError.value && !businessHint.value,
);
const draftKey = computed(() =>
  definitionId.value && formId.value
    ? startFormDraftKey(
        runtime.session.namespace,
        definitionId.value,
        formId.value,
      )
    : '',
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

/** 提交前的数据快照：与提交口径一致地剥离隐藏字段并重算公式。 */
function snapshotSubmitData() {
  return buildSubmitFormData({
    data: formData,
    permissions: permissions.value,
    rule: rule.value,
  });
}

function saveDraft() {
  const key = draftKey.value;
  if (!key || !ready.value || success.value || !revision.value) return;
  writeStartFormDraft(key, {
    title: title.value,
    formData: snapshotSubmitData(),
    updatedAt: Date.now(),
    ...(formVersionId.value ? { formVersionId: formVersionId.value } : {}),
  });
}

function scheduleDraftSave() {
  if (draftSaveSuppressed || !ready.value || success.value || !draftKey.value) {
    return;
  }
  if (draftTimer) clearTimeout(draftTimer);
  draftTimer = setTimeout(saveDraft, DRAFT_SAVE_DEBOUNCE);
}

/** 详情加载后恢复本地草稿：只回填当前表单仍存在的字段，版本失配仅提示。 */
function restoreDraft() {
  restoredFromDraft.value = false;
  draftStale.value = false;
  const key = draftKey.value;
  if (!key) return;
  const stored = readStartFormDraft(key);
  if (!stored) return;
  restoredFromDraft.value = true;
  draftStale.value = isStartFormDraftStale(stored, formVersionId.value);
  if (stored.title.trim()) title.value = stored.title;
  for (const [field, value] of Object.entries(stored.formData)) {
    if (field in formData) formData[field] = value;
  }
}

/** 清空草稿并恢复表单初始值，避免随后 watcher 立即把空表单重新写回。 */
async function clearDraft() {
  const key = draftKey.value;
  if (draftTimer) {
    clearTimeout(draftTimer);
    draftTimer = undefined;
  }
  if (key) removeStartFormDraft(key);
  draftSaveSuppressed = true;
  restoredFromDraft.value = false;
  draftStale.value = false;
  title.value = flowName.value || formName.value || '';
  resetFormData(nodes.value);
  attemptId = createStartAttemptId();
  await nextTick();
  draftSaveSuppressed = false;
}

watch(
  formData,
  () => {
    if (formulaTimer) clearTimeout(formulaTimer);
    formulaTimer = setTimeout(applyFormulas, FORMULA_DEBOUNCE);
    scheduleDraftSave();
  },
  { deep: true },
);

watch(title, scheduleDraftSave);

async function load() {
  const sequence = ++loadSequence;
  loading.value = true;
  loadError.value = '';
  businessHint.value = '';
  success.value = null;

  if (!definitionId.value) {
    loading.value = false;
    loadError.value = t('pages.app.start.form.missingDefinition');
    return;
  }
  if (!network.online) {
    loading.value = false;
    loadError.value = t('pages.app.common.networkOffline');
    return;
  }

  try {
    const form = await api.startableForm(definitionId.value);
    if (sequence !== loadSequence) return;
    if (Number(form.formType) !== 0) {
      businessHint.value = t('pages.app.start.businessHint');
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
    revision.value = resolveExpectedRevision(form);
    formName.value = form.formName ?? '';
    formId.value = String(form.id ?? '');
    formVersionId.value = String(form.startContext?.formVersionId ?? '');
    title.value = flowName.value || form.formName || '';
    draftSaveSuppressed = true;
    try {
      resetFormData(built);
      restoreDraft();
      attemptId = createStartAttemptId();
      await nextTick();
    } finally {
      draftSaveSuppressed = false;
    }
  } catch (reason) {
    if (sequence !== loadSequence) return;
    if (isBusinessFormRejection(reason)) {
      businessHint.value = t('pages.app.start.businessHint');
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
    submitError.value = t('pages.app.start.form.incomplete', {
      error: firstError,
    });
    return;
  }
  const blocking = collectUnsupportedRequiredFields(nodes.value, formData);
  if (blocking.length > 0) {
    submitError.value = t('pages.app.start.form.unsupportedRequired', {
      fields: blocking.join(t('pages.app.start.form.separator')),
    });
    return;
  }
  if (!revision.value) {
    submitError.value = t('pages.app.start.form.revisionExpired');
    return;
  }
  if (!network.online) {
    submitError.value = t('pages.app.start.form.offlineSubmit');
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
    // 失败重试复用同一键；一旦提交内容发生变化即视为新意图，换键避免后端指纹冲突。
    if (submitFailed && JSON.stringify(payload) !== lastIntent) {
      attemptId = createStartAttemptId();
    }
    lastIntent = JSON.stringify(payload);
    const result = await api.startOnlineForm(payload, {
      idempotencyKey: createStartIdempotencyKey(definitionId.value, attemptId),
    });
    success.value = result;
    submitFailed = false;
    // 成功后删除本地草稿并换新意图：再次发起同一流程不能复用上一单的幂等键。
    if (draftTimer) {
      clearTimeout(draftTimer);
      draftTimer = undefined;
    }
    if (draftKey.value) removeStartFormDraft(draftKey.value);
    restoredFromDraft.value = false;
    draftStale.value = false;
    attemptId = createStartAttemptId();
    showToast(t('pages.app.start.form.submitSuccess'));
  } catch (reason) {
    submitFailed = true;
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
  if (draftTimer) {
    clearTimeout(draftTimer);
    draftTimer = undefined;
    saveDraft();
  }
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
      :title="t('pages.app.start.form.desktopOnlyTitle')"
    >
      <template #action>
        <Button round type="primary" @click="goStart">
          {{ t('pages.app.start.form.backToList') }}
        </Button>
      </template>
    </MudEmptyState>

    <div v-else-if="success" class="start-form">
      <MudCard
        :subtitle="t('pages.app.start.form.successSubtitle')"
        :title="t('pages.app.start.form.submitSuccess')"
      >
        <p class="start-form__instance">
          {{
            t('pages.app.start.form.instanceNo', {
              id: success.instanceId,
            })
          }}
        </p>
      </MudCard>
    </div>

    <div v-else class="start-form">
      <div v-if="restoredFromDraft" class="start-form__draft" role="status">
        <p class="start-form__draft-text">
          {{
            draftStale
              ? t('pages.app.start.form.draftStale')
              : t('pages.app.start.form.draftRestored')
          }}
        </p>
        <Button plain :disabled="submitting" @click="clearDraft">
          {{ t('pages.app.start.form.draftClear') }}
        </Button>
      </div>

      <MudCard
        v-if="unsupported.length"
        class="start-form__unsupported"
        :title="t('pages.app.start.form.unsupportedTitle')"
      >
        <ul class="start-form__unsupported-list">
          <li v-for="item in unsupported" :key="item">{{ item }}</li>
        </ul>
        <p class="start-form__unsupported-tip">
          {{ t('pages.app.start.form.unsupportedTip') }}
        </p>
      </MudCard>

      <MudCard :title="t('pages.app.start.form.titleSection')">
        <Field
          v-model="title"
          :disabled="submitting"
          :label="t('pages.app.start.form.titleLabel')"
          maxlength="100"
          :placeholder="t('pages.app.start.form.titlePlaceholder')"
        />
      </MudCard>

      <MudCard :title="formName || t('pages.app.start.form.formContent')">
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
        <Button plain @click="goStart">
          {{ t('pages.app.start.form.backToList') }}
        </Button>
        <Button type="primary" @click="goTasks">
          {{ t('pages.app.start.form.goTasks') }}
        </Button>
      </MudActionBar>
      <MudActionBar
        v-else-if="ready"
        :hint="t('pages.app.start.form.submitHint')"
      >
        <Button :disabled="submitting" plain @click="goStart">
          {{ t('pages.app.common.cancel') }}
        </Button>
        <Button :loading="submitting" type="primary" @click="submit">
          {{ t('pages.app.start.form.submit') }}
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

.start-form__draft {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: space-between;
  padding: var(--mud-space-2) var(--mud-space-3);
  background: var(--mud-color-info-soft);
  border-radius: var(--mud-radius-md);
}

.start-form__draft-text {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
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
