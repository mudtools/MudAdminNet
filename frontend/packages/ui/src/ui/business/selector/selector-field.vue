<!--
  通用选择字段：只读触发器 + 选择弹窗，`v-model` 直接绑定业务主键。

  - 允许值由数据源决定，字段本身不认识任何业务实体；
  - 数据源声明不可用（无权限）或运行期 403 时退化为纯 ID 输入，不阻塞表单提交；
  - 已选值不在当前结果页时按 key 水合名称，水合失败显示 key 本身。
-->
<script setup lang="ts">
import type {
  SelectorItem,
  SelectorMode,
  SelectorSource,
} from '@mud/selectors';

import type {
  SelectorColumn,
  SelectorLabels,
  SelectorStatusOption,
} from './types';

import { computed, reactive, ref, watch } from 'vue';

import { hydrateSelectorItems } from '@mud/selectors';
import { useMudI18n } from '@mud/ui/locales';
import { Input } from 'antdv-next';

import SelectorDialog from './selector-dialog.vue';
import SelectorTrigger from './selector-trigger.vue';

const props = withDefaults(
  defineProps<{
    /** 允许范围（如授权名单）；为空表示不限制 */
    allowKeys?: string[];
    clearable?: boolean;
    columns?: SelectorColumn[];
    /** 打开弹窗时的默认分组 */
    defaultGroupId?: string;
    defaultStatus?: string;
    disabled?: boolean;
    excludeKeys?: string[];
    labels?: SelectorLabels;
    maxSelect?: number;
    mode?: SelectorMode;
    modelValue?: null | string | string[];
    okText?: string;
    placeholder?: string;
    source: SelectorSource;
    /** 仅渲染用的状态文案（不生成筛选项） */
    statusLabels?: Record<string, string>;
    /** 状态筛选项（同时参与列表标签渲染） */
    statusOptions?: SelectorStatusOption[];
    title?: string;
  }>(),
  {
    allowKeys: () => [],
    clearable: true,
    columns: () => [],
    defaultGroupId: undefined,
    defaultStatus: undefined,
    disabled: false,
    excludeKeys: () => [],
    maxSelect: 0,
    mode: 'single',
    modelValue: undefined,
    okText: '',
    placeholder: '',
    statusOptions: () => [],
    statusLabels: () => ({}),
    title: '',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string | string[] | undefined];
}>();

const { t } = useMudI18n();

const open = ref(false);
const degraded = ref(false);
/** 已选/已缓存对象的本地视图（共享会话缓存在数据源侧，按 key 取） */
const itemMap = reactive(new Map<string, SelectorItem>());
/** 退化态下用户手输的原始文本（多值用逗号分隔） */
const rawText = ref('');

function text(key: keyof SelectorLabels, args?: Record<string, unknown>) {
  const override = props.labels?.[key];
  if (override) {
    return args
      ? override.replaceAll(/\{(\w+)\}/g, (_match, name) =>
          String(args[name] ?? ''),
        )
      : override;
  }
  return t(`pages.components.selector.${key}`, args ?? {});
}

/** 归一化后的已选 key（单值宽容为字符串） */
const keys = computed(() => {
  const value = props.modelValue;
  if (Array.isArray(value)) {
    return value.map((item) => String(item)).filter(Boolean);
  }
  return value === null || value === undefined || value === ''
    ? []
    : [String(value)];
});

/** 数据源静态声明不可用（无权限）时从一开始就走 ID 输入 */
const unavailable = computed(() => props.source.available?.() === false);
const rawMode = computed(() => unavailable.value || degraded.value);

const displayText = computed(() =>
  keys.value.map((key) => itemMap.get(key)?.label ?? key).join(', '),
);

const dialogTitle = computed(
  () => props.title || text(props.mode === 'multiple' ? 'multiTitle' : 'title'),
);

function parseRaw(value: string): string[] {
  return value
    .split(/[,，、\s]+/)
    .map((item) => item.trim())
    .filter(Boolean);
}

function emitKeys(next: string[]) {
  if (props.mode === 'single') {
    emit('update:modelValue', next[0] || undefined);
    return;
  }
  emit('update:modelValue', [...next]);
}

function onRawInput(value: string) {
  rawText.value = value;
  emitKeys(parseRaw(value));
}

function onDialogFinish(_items: SelectorItem[], nextKeys: string[]) {
  emitKeys(nextKeys);
}

function onClear() {
  rawText.value = '';
  emit('update:modelValue', props.mode === 'single' ? undefined : []);
}

/** 正在水合的 key，避免 keys 重复变化时并发发起同一批水合请求 */
const hydrating = new Set<string>();
/** 数据源切换代次：用于丢弃旧数据源迟到返回的水合结果 */
let hydrateSeq = 0;

/** 已选值不在缓存里时补名称；失败保持 key 展示，不阻断使用 */
async function hydrate() {
  const source = props.source;
  const seq = hydrateSeq;
  const missing = keys.value.filter(
    (key) => !itemMap.has(key) && !hydrating.has(key),
  );
  if (missing.length === 0) {
    return;
  }
  missing.forEach((key) => hydrating.add(key));
  try {
    const result = await hydrateSelectorItems(source, missing);
    // 数据源切换后旧请求结果不得写回当前字段
    if (seq !== hydrateSeq || props.source !== source) {
      return;
    }
    for (const item of result.items) {
      itemMap.set(item.key, item);
    }
    if (result.degraded) {
      degraded.value = true;
    }
  } catch {
    // 水合失败仅保留 key 展示，不打断表单使用
  } finally {
    if (seq === hydrateSeq) {
      missing.forEach((key) => hydrating.delete(key));
    }
  }
}

watch(
  keys,
  (value) => {
    const parsed = parseRaw(rawText.value);
    if (parsed.join(',') !== value.join(',')) {
      rawText.value = value.join(',');
    }
    void hydrate();
  },
  { immediate: true },
);

watch(
  () => props.source,
  () => {
    // 切换数据源后旧对象的名称缓存与进行中的水合均已失效，清空后按当前值重新水合
    hydrateSeq += 1;
    hydrating.clear();
    itemMap.clear();
    degraded.value = false;
    void hydrate();
  },
);

defineExpose({
  /** 供表单按需判断是否需要渲染为必填/只读以外的形态 */
  isAvailable: () => !rawMode.value,
});
</script>

<template>
  <Input
    v-if="rawMode"
    :disabled="disabled"
    :placeholder="text('rawPlaceholder')"
    :value="rawText"
    allow-clear
    @update:value="onRawInput"
  />
  <template v-else>
    <SelectorTrigger
      :clearable="clearable"
      :count="keys.length"
      :disabled="disabled"
      :placeholder="placeholder || text('placeholder')"
      :value="displayText"
      @clear="onClear"
      @open="open = true"
    />
    <SelectorDialog
      v-model:open="open"
      :allow-keys="allowKeys"
      :columns="columns"
      :default-group-id="defaultGroupId"
      :default-status="defaultStatus"
      :exclude-keys="excludeKeys"
      :initial-keys="keys"
      :labels="labels"
      :max-select="maxSelect"
      :mode="mode"
      :ok-text="okText"
      :source="source"
      :status-labels="statusLabels"
      :status-options="statusOptions"
      :title="dialogTitle"
      @degrade="degraded = true"
      @finish="onDialogFinish"
    />
  </template>
</template>
