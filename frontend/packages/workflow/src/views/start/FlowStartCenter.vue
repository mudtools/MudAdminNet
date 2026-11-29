<!--
  共享发起流程中心：同时支持在线表单与业务表单。
  - 左侧：搜索 / 常用 / 最近 / 分类分组；右侧：在线表单填写或业务表单安全入口
  - 草稿只做本地 localStorage（命名空间 + 定义 id + 表单 id），不做服务端草稿
-->
<script setup lang="ts">
import type {
  StartableDefinition,
  WorkflowExecutionForm,
} from '@mud/workflow/core';

import {
  computed,
  onBeforeUnmount,
  onMounted,
  ref,
  useTemplateRef,
  watch,
} from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import {
  normalizeFieldPermissions,
  openBusinessForm,
  readWorkflowStartUsage,
  recordWorkflowStartUsage,
} from '@mud/workflow/core';
import {
  Alert,
  Button,
  Card,
  Empty,
  Input,
  message,
  Modal,
  Spin,
  Tag,
} from 'antdv-next';

import { useWorkflowContext } from '../context.js';
import FormRender from './FormRender.vue';

const context = useWorkflowContext();
const storageNamespace = context.namespace?.trim() || 'workflow';
const DRAFT_PREFIX = `${storageNamespace}:start:draft`;
const LAST_KEY = `${storageNamespace}:start:last`;

const route = useRoute();
const router = useRouter();
const loading = ref(false);
const choosing = ref(false);
const loadError = ref('');
const selectionError = ref('');
const formError = ref('');
const submitting = ref(false);
const openingBusiness = ref(false);
const items = ref<StartableDefinition[]>([]);
const selected = ref<StartableDefinition>();
const form = ref<null | WorkflowExecutionForm>();
const title = ref('');
const keyword = ref('');
const initialFormData = ref<Record<string, any>>({});
const restoredFromDraft = ref(false);
const usage = ref(readWorkflowStartUsage(storageNamespace));
const renderRef = useTemplateRef<InstanceType<typeof FormRender>>('renderRef');

interface StartDraft {
  title: string;
  formData: Record<string, any>;
  updatedAt: number;
}

interface ItemSection {
  key: string;
  title: string;
  items: StartableDefinition[];
}

const currentFormName = computed(
  () => form.value?.form?.formName ?? selected.value?.formName,
);
const fieldPermissions = computed(() =>
  normalizeFieldPermissions(
    form.value?.fieldPermissions ?? selected.value?.fieldPermissions,
  ),
);

/** 按表单分类分组，未分类固定排最后（分类来自 R1-01 表单分类） */
const groups = computed(() => {
  const map = new Map<string, StartableDefinition[]>();
  for (const item of items.value) {
    const key = item.formCategoryName ?? '未分类';
    if (!map.has(key)) {
      map.set(key, []);
    }
    map.get(key)!.push(item);
  }
  return [...map.entries()]
    .map(([name, list]) => ({ name, items: list }))
    .sort((a, b) => {
      if (a.name === '未分类') return 1;
      if (b.name === '未分类') return -1;
      return 0;
    });
});

const filteredItems = computed(() => {
  const kw = keyword.value.trim().toLowerCase();
  if (!kw) {
    return items.value;
  }
  return items.value.filter((item) =>
    [item.flowName, item.formName, item.flowCode].some((value) =>
      (value ?? '').toLowerCase().includes(kw),
    ),
  );
});

function usageOf(item: StartableDefinition) {
  return usage.value[String(item.definitionId)];
}

/** 常用：按发起次数倒序取 3 条 */
const frequentItems = computed(() =>
  items.value
    .filter((item) => (usageOf(item)?.count ?? 0) > 0)
    .sort((a, b) => (usageOf(b)?.count ?? 0) - (usageOf(a)?.count ?? 0))
    .slice(0, 3),
);

/** 最近：按最后发起时间倒序取 3 条，排除已在常用中展示的 */
const recentItems = computed(() => {
  const frequentIds = new Set(
    frequentItems.value.map((item) => String(item.definitionId)),
  );
  return Object.entries(usage.value)
    .filter(([id, entry]) => entry.lastAt > 0 && !frequentIds.has(String(id)))
    .sort((a, b) => b[1].lastAt - a[1].lastAt)
    .map(([id]) =>
      items.value.find((item) => String(item.definitionId) === String(id)),
    )
    .filter((item): item is StartableDefinition => Boolean(item))
    .slice(0, 3);
});

const sections = computed<ItemSection[]>(() => {
  if (keyword.value.trim()) {
    return [
      {
        key: 'search',
        title: `搜索结果（${filteredItems.value.length}）`,
        items: filteredItems.value,
      },
    ];
  }
  const result: ItemSection[] = [];
  if (frequentItems.value.length > 0) {
    result.push({ key: 'frequent', title: '常用', items: frequentItems.value });
  }
  if (recentItems.value.length > 0) {
    result.push({ key: 'recent', title: '最近', items: recentItems.value });
  }
  for (const group of groups.value) {
    result.push({
      key: `cat:${group.name}`,
      title: group.name,
      items: group.items,
    });
  }
  return result;
});

/* ---------------- localStorage：草稿 / 使用频次 / 上次选择 ---------------- */

function safeRead(key: string): null | string {
  try {
    return localStorage.getItem(key);
  } catch {
    // 隐私模式或存储被禁用时降级为无草稿
    return null;
  }
}

function safeWrite(key: string, value: string) {
  try {
    localStorage.setItem(key, value);
  } catch {
    // 配额不足等场景静默降级，不影响发起
  }
}

function safeRemove(key: string) {
  try {
    localStorage.removeItem(key);
  } catch {
    // 同上
  }
}

function draftKey(item: StartableDefinition) {
  return `${DRAFT_PREFIX}:${item.definitionId}:${item.formId}`;
}

function readDraft(item: StartableDefinition): StartDraft | undefined {
  const raw = safeRead(draftKey(item));
  if (!raw) {
    return undefined;
  }
  try {
    const parsed = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object') {
      return undefined;
    }
    return {
      title: typeof parsed.title === 'string' ? parsed.title : '',
      formData:
        parsed.formData && typeof parsed.formData === 'object'
          ? parsed.formData
          : {},
      updatedAt: Number(parsed.updatedAt ?? 0),
    };
  } catch {
    return undefined;
  }
}

let draftTimer: ReturnType<typeof setTimeout> | undefined;
let dirty = false;

function cancelDraftTimer() {
  if (draftTimer) {
    clearTimeout(draftTimer);
    draftTimer = undefined;
  }
}

function saveDraft() {
  cancelDraftTimer();
  const item = selected.value;
  if (!item || !form.value || !dirty) {
    return;
  }
  safeWrite(
    draftKey(item),
    JSON.stringify({
      title: title.value,
      formData: renderRef.value?.getData() ?? {},
      updatedAt: Date.now(),
    }),
  );
}

/** 标题输入/表单改动后防抖落草稿 */
function markDirty() {
  dirty = true;
  cancelDraftTimer();
  draftTimer = setTimeout(saveDraft, 400);
}

function discardDraft(item = selected.value) {
  cancelDraftTimer();
  dirty = false;
  if (item) {
    safeRemove(draftKey(item));
  }
}

function recordUsage(item: StartableDefinition) {
  usage.value = recordWorkflowStartUsage(
    storageNamespace,
    String(item.definitionId),
  );
}

async function refreshAfterAccessFailure(error: unknown) {
  const denied =
    error instanceof UnauthorizedException ||
    (error instanceof BusinessException && [401, 403].includes(error.code));
  if (!denied) return;
  try {
    items.value = await context.api.start.list();
    if (
      selected.value &&
      !items.value.some(
        (item) =>
          String(item.definitionId) === String(selected.value?.definitionId),
      )
    ) {
      ++chooseToken;
      selected.value = undefined;
      form.value = undefined;
      formError.value = '';
      title.value = '';
      initialFormData.value = {};
      restoredFromDraft.value = false;
      choosing.value = false;
    }
  } catch {
    // 全局 401 处理会清理会话；列表刷新失败时保留当前错误提示。
  }
}

function clearStartedForm(item: StartableDefinition) {
  recordUsage(item);
  discardDraft(item);
  if (selected.value !== item) return;
  ++chooseToken;
  selected.value = undefined;
  form.value = undefined;
  formError.value = '';
  title.value = '';
  initialFormData.value = {};
  restoredFromDraft.value = false;
  choosing.value = false;
}

/* ---------------- 页面行为 ---------------- */

function defaultTitle(item: StartableDefinition) {
  return `${item.flowName ?? '流程'} - ${new Date().toLocaleDateString()}`;
}

function isBusinessForm(item: StartableDefinition) {
  return item.formType === 1;
}

function requestedDefinitionId() {
  const value = route.query.definitionId;
  return typeof value === 'string' ? value.trim() : '';
}

async function selectRequestedDefinition() {
  selectionError.value = '';
  const definitionId = requestedDefinitionId();
  if (!definitionId) {
    return false;
  }
  const item = items.value.find(
    (candidate) => String(candidate.definitionId) === definitionId,
  );
  if (!item) {
    selectionError.value = '未找到指定的可发起流程，请检查链接或刷新列表。';
    return false;
  }
  await choose(item);
  return true;
}

async function load() {
  loading.value = true;
  loadError.value = '';
  selectionError.value = '';
  try {
    items.value = await context.api.start.list();
    if (items.value.length > 0) {
      if (route.query.definitionId !== undefined) {
        await selectRequestedDefinition();
      } else {
        const lastId = String(safeRead(LAST_KEY) ?? '');
        const last = items.value.find(
          (item) => String(item.definitionId) === lastId,
        );
        await choose(last ?? items.value[0]!);
      }
    } else if (requestedDefinitionId()) {
      selectionError.value = '未找到指定的可发起流程，请检查链接或刷新列表。';
    }
  } catch (error) {
    loadError.value =
      error instanceof Error ? error.message : '可发起流程加载失败';
  } finally {
    loading.value = false;
  }
}

let chooseToken = 0;

async function choose(item: StartableDefinition, force = false) {
  if (submitting.value) {
    return;
  }
  if (
    !force &&
    String(selected.value?.definitionId) === String(item.definitionId)
  ) {
    return;
  }
  const token = ++chooseToken;
  saveDraft();
  selected.value = item;
  form.value = undefined;
  formError.value = '';
  restoredFromDraft.value = false;
  title.value = '';
  initialFormData.value = {};
  if (isBusinessForm(item)) {
    choosing.value = false;
    safeWrite(LAST_KEY, String(item.definitionId));
    return;
  }
  choosing.value = true;
  try {
    const detail = await context.api.start.loadOnlineForm(item.definitionId);
    if (token !== chooseToken) {
      return;
    }
    const draft = readDraft(item);
    title.value = draft?.title || defaultTitle(item);
    initialFormData.value = draft?.formData ?? {};
    restoredFromDraft.value = Boolean(draft);
    form.value = detail;
    safeWrite(LAST_KEY, String(item.definitionId));
  } catch (error) {
    if (token === chooseToken) {
      formError.value =
        error instanceof Error ? error.message : '在线表单加载失败';
      void refreshAfterAccessFailure(error);
    }
  } finally {
    if (token === chooseToken) {
      choosing.value = false;
    }
  }
}

function clearDraft() {
  const item = selected.value;
  if (!item) {
    return;
  }
  Modal.confirm({
    title: '清空当前填写',
    content: '将删除本地草稿并重置表单内容，删除后不可恢复。',
    okText: '清空',
    cancelText: '取消',
    onOk: () => {
      discardDraft(item);
      title.value = defaultTitle(item);
      initialFormData.value = {};
      restoredFromDraft.value = false;
      renderRef.value?.reset();
    },
  });
}

async function submit() {
  const item = selected.value;
  if (!item || !form.value?.form || submitting.value) {
    return;
  }
  submitting.value = true;
  try {
    if (!title.value.trim()) {
      message.warning('请输入流程标题');
      return;
    }
    const renderer = renderRef.value;
    await renderer?.waitForUploads();
    if (!(await renderer?.validate())) {
      message.warning('请完善表单必填项');
      return;
    }
    if (selected.value !== item) {
      message.warning('流程选择已变化，请重新确认后再发起');
      return;
    }
    // 提交全程使用同一流程与渲染器快照，避免异步校验期间切换流程。
    const formData = renderer?.getData() ?? {};
    await context.api.start.startOnline({
      definitionId: String(item.definitionId),
      businessTitle: title.value.trim(),
      formData,
    });
  } catch (error) {
    message.error(
      error instanceof Error ? error.message : '流程发起失败，请稍后重试',
    );
    void refreshAfterAccessFailure(error);
    return;
  } finally {
    submitting.value = false;
  }

  clearStartedForm(item);
  message.success('发起成功');
  try {
    await router.push({ path: '/task/taskWaiting' });
  } catch {
    message.warning(
      '流程已发起，但未能自动打开待办页面，请手动前往待办任务查看',
    );
  }
}

async function openSelectedBusinessForm() {
  const item = selected.value;
  if (!item || !isBusinessForm(item) || openingBusiness.value) {
    return;
  }
  if (!item.formPath) {
    message.error('该业务流程未配置表单地址');
    return;
  }
  openingBusiness.value = true;
  try {
    const opened = await openBusinessForm(router, {
      definitionId: String(item.definitionId),
      flowCode: item.flowCode,
      formPath: item.formPath,
      from: 'start-center',
    });
    if (!opened) {
      message.error('业务表单地址无效或不可访问，请联系管理员');
    }
  } finally {
    openingBusiness.value = false;
  }
}

watch(
  () => route.query.definitionId,
  () => {
    if (!loading.value && items.value.length > 0) {
      void selectRequestedDefinition();
    }
  },
);

onMounted(() => {
  void load();
});
onBeforeUnmount(() => {
  ++chooseToken;
  saveDraft();
  cancelDraftTimer();
});
</script>

<template>
  <div class="p-4">
    <Alert
      v-if="loadError"
      type="error"
      show-icon
      :message="loadError"
      class="mb-4"
    >
      <template #action>
        <Button size="small" @click="load">重试</Button>
      </template>
    </Alert>
    <Alert
      v-if="selectionError"
      type="warning"
      show-icon
      :message="selectionError"
      class="mb-4"
    />
    <Spin :spinning="loading">
      <Empty
        v-if="!loading && !loadError && items.length === 0"
        description="暂无可发起的流程，请联系管理员配置流程和发起范围"
      />
      <div v-else class="flex flex-col gap-4 lg:flex-row">
        <Card class="w-full shrink-0 lg:w-80" size="small" title="可发起流程">
          <Input
            v-model:value="keyword"
            allow-clear
            placeholder="搜索流程 / 表单名称"
          />
          <div class="mt-3 flex flex-col gap-3">
            <Empty
              v-if="keyword.trim() && filteredItems.length === 0"
              description="没有匹配的流程"
            />
            <div v-for="section in sections" :key="section.key">
              <div
                class="mb-1 px-1 text-xs font-medium tracking-wide text-gray-400"
              >
                {{ section.title }}
              </div>
              <div class="flex flex-col gap-2">
                <button
                  v-for="item in section.items"
                  :key="`${section.key}:${item.definitionId}`"
                  type="button"
                  :disabled="submitting || choosing || openingBusiness"
                  class="cursor-pointer rounded-md border px-3 py-2 text-left disabled:cursor-not-allowed disabled:opacity-50"
                  :class="
                    String(selected?.definitionId) === String(item.definitionId)
                      ? 'border-primary text-primary'
                      : 'border-transparent hover:bg-gray-50'
                  "
                  @click="choose(item)"
                >
                  <div class="font-medium">
                    {{ item.flowName }}
                    <Tag v-if="item.formType === 1" size="small" class="ml-1">
                      业务表单
                    </Tag>
                  </div>
                  <div class="text-xs text-gray-500">
                    {{ item.formType === 1 ? '业务填报页面' : item.formName }} ·
                    {{ item.version }}
                  </div>
                </button>
              </div>
            </div>
          </div>
        </Card>

        <Card
          class="min-w-0 flex-1"
          size="small"
          :title="currentFormName || '填写表单'"
          :loading="choosing"
        >
          <Alert
            v-if="formError"
            type="error"
            show-icon
            :message="formError"
            class="mb-4"
          >
            <template #action>
              <Button
                v-if="selected"
                size="small"
                @click="choose(selected, true)"
              >
                重试
              </Button>
            </template>
          </Alert>
          <template v-if="selected?.formType === 1">
            <Alert
              type="info"
              show-icon
              message="该流程使用业务表单，打开后将跳转至业务填报页面。"
              class="mb-4"
            />
            <Button
              type="primary"
              :loading="openingBusiness"
              @click="openSelectedBusinessForm"
            >
              打开业务表单
            </Button>
          </template>
          <template v-else-if="form?.form">
            <div class="mb-4">
              <div class="mb-1 text-sm text-gray-500">
                <span class="mr-1 text-red-500">*</span>流程标题
                <span
                  v-if="restoredFromDraft"
                  class="ml-2 text-xs text-gray-400"
                >
                  已恢复本地草稿
                </span>
              </div>
              <Input
                v-model:value="title"
                allow-clear
                :maxlength="1000"
                placeholder="请输入流程标题"
                @update:value="markDirty"
              />
            </div>
            <FormRender
              ref="renderRef"
              :content="form.form?.formContent"
              :field-permissions="fieldPermissions"
              :model-value="initialFormData"
              @change="markDirty"
            />
            <div class="mt-4 flex items-center gap-2">
              <Button type="primary" :loading="submitting" @click="submit">
                发起
              </Button>
              <Button @click="clearDraft">清空草稿</Button>
            </div>
          </template>
        </Card>
      </div>
    </Spin>
  </div>
</template>
