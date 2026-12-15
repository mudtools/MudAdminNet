<script setup lang="ts">
import type { AiQuotaSubjectType } from '@mud/contracts/ai';

import { computed, onMounted, ref } from 'vue';

import { roleOptionSelect } from '@/api/system/role';
import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect } from '@/components';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { getPopupContainer } from '@/utils';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Select } from 'antdv-next';

/**
 * 额度主体选择：按主体类型渲染用户选择器 / 部门树 / 角色下拉。
 * 全局默认没有主体 ID，由调用方隐藏该字段（本组件不渲染任何内容）。
 */
const props = withDefaults(
  defineProps<{
    /** 筛选场景允许选中已停用账号（列表里可能存在停用主体的绑定） */
    allowInactive?: boolean;
    modelValue?: string | string[];
    /** 批量场景多选 */
    multiple?: boolean;
    placeholder?: string;
    subjectType: AiQuotaSubjectType;
  }>(),
  {
    allowInactive: false,
    modelValue: undefined,
    multiple: false,
    placeholder: '',
  },
);

const emit = defineEmits<{
  'update:modelValue': [value: string | string[] | undefined];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

// 筛选场景允许命中已停用账号；新增/编辑绑定时停用账号置灰不可选（后端同样会拒绝）
const userSource = createUserSelectorSource({
  disableInactive: !props.allowInactive,
});
const roleOptions = ref<{ label: string; value: string }[]>([]);

/** 单选值（用户选择器 / 部门树 / 单选角色） */
const singleValue = computed<string | undefined>(() => {
  const current = props.modelValue;
  return Array.isArray(current) ? current[0] : current;
});

/** 多选值（批量部门 / 批量角色） */
const multiValue = computed<string[]>(() => {
  const current = props.modelValue;
  if (Array.isArray(current)) {
    return current;
  }
  return current ? [current] : [];
});

function onSingle(next: unknown) {
  const value = next == null || next === '' ? undefined : String(next);
  emit('update:modelValue', value);
}

function onMulti(next: unknown) {
  const list = Array.isArray(next) ? next : next == null ? [] : [next];
  emit(
    'update:modelValue',
    list.map((item) => String(item)),
  );
}

/** 用户选择器单/多选共用入口（按返回值形态分流） */
function onModelValue(next: unknown) {
  if (Array.isArray(next)) {
    onMulti(next);
    return;
  }
  onSingle(next);
}

async function loadRoleOptions() {
  try {
    const roles = await roleOptionSelect();
    roleOptions.value = (roles ?? []).map((role) => ({
      label: role.roleName,
      value: String(role.roleId),
    }));
  } catch (error) {
    // 角色清单读取失败不阻断表单：无 system:role:query 时由页面给出空态提示
    console.error(error);
  }
}

onMounted(() => {
  if (props.subjectType === 'Role') {
    void loadRoleOptions();
  }
});
</script>

<template>
  <SelectorField
    v-if="props.subjectType === 'User'"
    :columns="userSelectorColumns(t)"
    :labels="userSelectorLabels(t)"
    :mode="props.multiple ? 'multiple' : 'single'"
    :model-value="props.multiple ? multiValue : singleValue"
    :placeholder="
      props.placeholder || t('pages.ai-quota.userTargetPlaceholder')
    "
    :source="userSource"
    :status-options="userStatusOptions(t)"
    :title="t('pages.ai-quota.userTargetLabel')"
    @update:model-value="onModelValue"
  />
  <DeptTreeSelect
    v-else-if="props.subjectType === 'Dept' && props.multiple"
    :api="getDeptTree"
    multiple
    :placeholder="
      props.placeholder || t('pages.ai-quota.deptTargetPlaceholder')
    "
    :values="multiValue"
    @update:values="onMulti"
  />
  <DeptTreeSelect
    v-else-if="props.subjectType === 'Dept'"
    :api="getDeptTree"
    :placeholder="
      props.placeholder || t('pages.ai-quota.deptTargetPlaceholder')
    "
    :value="singleValue"
    @update:value="onSingle"
  />
  <Select
    v-else-if="props.subjectType === 'Role' && props.multiple"
    allow-clear
    class="w-full"
    :get-popup-container="getPopupContainer"
    mode="multiple"
    option-filter-prop="label"
    :options="roleOptions"
    :placeholder="
      props.placeholder || t('pages.ai-quota.roleTargetPlaceholder')
    "
    show-search
    :value="multiValue"
    @update:value="onMulti"
  />
  <Select
    v-else-if="props.subjectType === 'Role'"
    allow-clear
    class="w-full"
    :get-popup-container="getPopupContainer"
    option-filter-prop="label"
    :options="roleOptions"
    :placeholder="
      props.placeholder || t('pages.ai-quota.roleTargetPlaceholder')
    "
    show-search
    :value="singleValue"
    @update:value="onSingle"
  />
</template>
