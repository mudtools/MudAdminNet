<script setup lang="ts">
import type { AiQuotaTargetType } from '@mud/contracts/ai';

import { ref, watch } from 'vue';

import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect } from '@/components';
import {
  createUserSelectorSource,
  userSelectorColumns,
} from '@/components/selectors';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Button, Form, FormItem, Input } from 'antdv-next';

const props = defineProps<{
  targetType: AiQuotaTargetType;
}>();

const emit = defineEmits<{ reset: []; submit: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const keyword = ref<string>();
// 选择器与部门树组件的取值均为字符串主键，提交时再交给查询/保存参数
const targetId = ref<string>();
const userSource = createUserSelectorSource();

/** 切换用户/部门维度后原目标不再适用，必须清空否则会拿用户 ID 去查部门 */
watch(
  () => props.targetType,
  () => {
    targetId.value = undefined;
  },
);

function getValues() {
  const trimmed = String(keyword.value ?? '').trim();
  return {
    keyword: trimmed || undefined,
    targetId: targetId.value,
  };
}

function resetFields() {
  keyword.value = undefined;
  targetId.value = undefined;
}

function handleReset() {
  resetFields();
  emit('reset');
}

defineExpose({ getValues, resetFields });
</script>

<template>
  <Form class="flex flex-wrap items-center gap-x-4 gap-y-2" layout="inline">
    <FormItem
      :label="
        t(
          props.targetType === 'User'
            ? 'pages.ai-quota.userTargetLabel'
            : 'pages.ai-quota.deptTargetLabel',
        )
      "
    >
      <SelectorField
        v-if="props.targetType === 'User'"
        v-model="targetId"
        :columns="userSelectorColumns(t)"
        :placeholder="t('pages.ai-quota.userTargetPlaceholder')"
        :source="userSource"
        :title="t('pages.ai-quota.userTargetLabel')"
      />
      <DeptTreeSelect
        v-else
        v-model:value="targetId"
        :api="getDeptTree"
        class="min-w-56"
      />
    </FormItem>
    <FormItem :label="t('pages.ai-quota.keywordLabel')">
      <Input
        v-model:value="keyword"
        allow-clear
        class="w-56"
        :placeholder="t('pages.ai-quota.keywordPlaceholder')"
        @press-enter="emit('submit')"
      />
    </FormItem>
    <FormItem>
      <Button type="primary" @click="emit('submit')">
        {{ t('pages.common.search') }}
      </Button>
      <Button class="ml-2" @click="handleReset">
        {{ t('pages.common.reset') }}
      </Button>
    </FormItem>
  </Form>
</template>
