<!--
  发起流程：仅列出已发布且绑定在线表单的定义。
  - 左侧：搜索 / 常用 / 最近 / 分类分组；右侧：标题必填（与服务端同口径）+ 表单渲染
  - 草稿只做本地 localStorage（定义 id + 表单 id），提交或清空后删除；不做服务端草稿
-->
<script setup lang="ts">
import type {
  FlowFormVo,
  StartableDefinitionVo,
} from '@/api/workflow/form/model';

import { computed, onBeforeUnmount, onMounted, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  flowFormStart,
  flowFormStartable,
  flowFormStartableInfo,
} from '@/api/workflow/form';
import {
  Alert,
  Button,
  Card,
  Empty,
  Input,
  message,
  Modal,
  Spin,
} from 'antdv-next';

import FormRender from '../components/form-render.vue';

const DRAFT_PREFIX = 'workflow:start:draft';
const USAGE_KEY = 'workflow:start:usage';
const LAST_KEY = 'workflow:start:last';

const router = useRouter();
const loading = ref(false);
const choosing = ref(false);
const loadError = ref('');
const formError = ref('');
const submitting = ref(false);
const items = ref<StartableDefinitionVo[]>([]);
const selected = ref<StartableDefinitionVo>();
const form = ref<FlowFormVo>();
const title = ref('');
const keyword = ref('');
const initialFormData = ref<Record<string, any>>({});
const restoredFromDraft = ref(false);
const usage = ref<UsageMap>(readUsage());
const renderRef = useTemplateRef<InstanceType<typeof FormRender>>('renderRef');

interface UsageEntry {
  count: number;
  lastAt: number;
}
type UsageMap = Record<string, UsageEntry>;

interface StartDraft {
  title: string;
  formData: Record<string, any>;
  updatedAt: number;
}

interface ItemSection {
  key: string;
  title: string;
  items: StartableDefinitionVo[];
}

const currentFormName = computed(
  () => form.value?.formName ?? selected.value?.formName,
);

/** 按表单分类分组，未分类固定排最后（分类来自 R1-01 表单分类） */
const groups = computed(() => {
  const map = new Map<string, StartableDefinitionVo[]>();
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

function usageOf(item: StartableDefinitionVo) {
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
    .filter((item): item is StartableDefinitionVo => Boolean(item))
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

function readUsage(): UsageMap {
  const raw = safeRead(USAGE_KEY);
  if (!raw) {
    return {};
  }
  try {
    const parsed = JSON.parse(raw);
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

function draftKey(item: StartableDefinitionVo) {
  return `${DRAFT_PREFIX}:${item.definitionId}:${item.formId}`;
}

function readDraft(item: StartableDefinitionVo): StartDraft | undefined {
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

function recordUsage(item: StartableDefinitionVo) {
  const map = readUsage();
  const key = String(item.definitionId);
  const entry = map[key] ?? { count: 0, lastAt: 0 };
  map[key] = { count: entry.count + 1, lastAt: Date.now() };
  safeWrite(USAGE_KEY, JSON.stringify(map));
  usage.value = map;
}

/* ---------------- 页面行为 ---------------- */

function defaultTitle(item: StartableDefinitionVo) {
  return `${item.flowName ?? '流程'} - ${new Date().toLocaleDateString()}`;
}

async function load() {
  loading.value = true;
  loadError.value = '';
  try {
    items.value = await flowFormStartable();
    if (items.value.length > 0) {
      const lastId = String(safeRead(LAST_KEY) ?? '');
      const last = items.value.find(
        (item) => String(item.definitionId) === lastId,
      );
      await choose(last ?? items.value[0]!);
    }
  } catch (error) {
    loadError.value =
      error instanceof Error ? error.message : '可发起流程加载失败';
  } finally {
    loading.value = false;
  }
}

let chooseToken = 0;

async function choose(item: StartableDefinitionVo, force = false) {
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
  choosing.value = true;
  try {
    const detail = await flowFormStartableInfo(item.definitionId);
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
  if (!item || !form.value || submitting.value) {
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
    await flowFormStart({
      definitionId: String(item.definitionId),
      businessTitle: title.value.trim(),
      formData,
    });
    if (
      selected.value !== item ||
      String(selected.value?.definitionId) !== String(item.definitionId) ||
      String(selected.value?.formId) !== String(item.formId)
    ) {
      message.warning('流程选择已变化，本次发起结果未计入当前流程');
      return;
    }
    recordUsage(item);
    discardDraft(item);
    message.success('发起成功');
    await router.push({ path: '/workflow/task/taskWaiting' });
  } catch (error) {
    message.error(
      error instanceof Error ? error.message : '流程发起失败，请稍后重试',
    );
  } finally {
    submitting.value = false;
  }
}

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
    <Spin :spinning="loading">
      <Empty
        v-if="!loading && !loadError && items.length === 0"
        description="当前没有绑定在线表单且已发布的流程"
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
                  :disabled="submitting || choosing"
                  class="cursor-pointer rounded-md border px-3 py-2 text-left disabled:cursor-not-allowed disabled:opacity-50"
                  :class="
                    String(selected?.definitionId) === String(item.definitionId)
                      ? 'border-primary text-primary'
                      : 'border-transparent hover:bg-gray-50'
                  "
                  @click="choose(item)"
                >
                  <div class="font-medium">{{ item.flowName }}</div>
                  <div class="text-xs text-gray-500">
                    {{ item.formName }} · {{ item.version }}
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
          <template v-if="form">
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
              :content="form.formContent"
              :field-permissions="selected?.fieldPermissions"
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
